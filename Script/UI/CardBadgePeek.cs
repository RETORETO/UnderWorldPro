using Godot;
using Script.Game.Entities;
using System;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>
    /// 【P3b·2026-10-18】角标悬浮展开面板：在宿主卡旁边横向列出被折叠的成员卡面。
    ///
    /// 【2026-10-18 用户口径】① 封印卡与附属卡来自两个不同区域 ⇒ 面板**一次只列一种**
    /// （标题写明"封印卡"或"附属卡"，由调用方按 `CardBadgeKind` 过滤后传入）；
    /// ② 面板里的卡**双击＝发动激活能力**（如 JC020 引匕的飞刀：横置自身横置目标暗藏者）——
    /// 这些卡被折叠成角标后，场上已经没有可双击的卡面了，双击入口必须在这里补回来。
    ///
    /// 定位＝`Layers.CardHoverPreview`（830），与整卡预览同层但**互斥**（视图在展开前先关掉整卡预览，
    /// 保证同一时刻只有一个浮层）。位置优先放在宿主**上方**（不遮住宿主与争夺区），空间不足则放下方，
    /// 最后统一钳进视口。
    ///
    /// 出口：
    ///  · 单击成员 → `onPick(uid)`：调用方只把它转成 `CardPickWindow.SelectByUid`
    ///    （**只置选中、不提交**，仍需用户按「确认」）；没有选择窗时纯浏览。**单击绝不关闭面板**。
    ///  · 双击成员 → `onActivate(cardUI)`：走既有双击激活链路（`Arena.OpenAttachmentActivateChoice`
    ///    / `ArenaOl.OnAttachmentDoubleClicked`），是否真的可发动、要不要取目标、横置与付费
    ///    全部由 Controller/服务端把关，本面板不写 Model。
    ///
    /// 【2026-10-19 修复·"hover 展开后点附属卡，窗口直接关、效果发不动"】根因是三处叠加：
    ///  ① 面板里的卡是**真 `CardUI`**，`MouseEntered` 会向 `CardPreviewBus` 申请整卡预览 ⇒ 预览浮层
    ///     与本面板同层(830)但后创建、直接盖住面板；鼠标落点随之变成"在预览上"，面板 0.25s 后被判
    ///     "鼠标离开"自动收起；
    ///  ② 联机端把**单击**出口写成了"收起面板"（`_ => HideNow()`），而双击的第一次按下就是单击 ⇒
    ///     第二次按下时面板已不在，`DoubleClick` 永远等不到；
    ///  ③ 两个视图的 `_Input`（先于 Control `_GuiInput`）会在命中场上"可发动卡/手牌"时 `AcceptEvent()`
    ///     把左键吞掉 ⇒ 面板里的卡收不到任何鼠标事件。
    /// 修法：**命中槽自己收鼠标**（内层 CardUI 只作画、`MouseFilter=Ignore`）＋ 自持双击时间窗 ＋
    /// 视图 `_Input` 对"面板内落点"放行。另外面板必须**照实表现横置**（横置卡旋转 90°）。
    /// </summary>
    public partial class CardBadgePeek : Control
    {
        private const float CardScale = 0.55f;      // 展开态每张卡的缩放（约 77×108）
        /// <summary>
        /// 【2026-10-19 用户口径】面板**一次最多显示 11.5 张**（第 12 张露半张＝"右边还有卡"的提示），
        /// 超出的部分靠**卡片外侧底部的横向滚动条**左右拖动查看——不再硬截断成"…（共 N 张）"。
        /// </summary>
        private const float VisibleCards = 11.5f;
        /// <summary>给横向滚动条预留的高度（滚动条在卡片下方、面板内部底端）。</summary>
        private const float ScrollBarH = 14f;
        private const float Gap = 6f;
        private const float Pad = 6f;

        /// <summary>双击时间窗（毫秒）：与 `Arena.TryHandleHandActivationDoubleClick` 同口径（Godot 默认 400ms）。</summary>
        private const ulong DoubleClickMs = 420UL;

        /// <summary>
        /// 【2026-10-21】slot → 成员浮层 的**过渡宽限**（毫秒）。
        /// 鼠标从卡面移到旁边的浮层要跨 12px 间隙，这段时间内 slot 已 `Exited`、浮层还没进 ⇒
        /// 不留宽限就会"一移动就关"。120ms 对 500px/s 的鼠标速度有 10 倍余量。
        /// 与面板级的 0.25s 收起阈值**互相独立**（那个管整个面板，这个只管单卡浮层）。
        /// </summary>
        private const ulong MemberHoverGraceMs = 120UL;

        /// <summary>独占标记（`CardPreviewBus.ClaimExclusive` 用；面板收起时释放）。</summary>
        public const string ExclusiveTag = "BadgePeek";

        private PanelContainer _panel;
        private VBoxContainer _column;
        private Label _title;
        private ScrollContainer _scroll;
        private HBoxContainer _row;
        private Action<string> _onPick;
        private Action<CardUI> _onActivate;

        /// <summary>
        /// 【2026-10-21·用户口径】面板内成员的**完整卡面浮层**（需求 2：HOVER 区的卡也要能悬浮看卡面）。
        /// 面板自持一个实例、**不走 `CardPreviewBus`**：
        ///  · 走总线会被自己刚声明的独占挡掉（自锁）；
        ///  · 而且总线解析的是"窗口自带浮层"，在面板语境下没有意义。
        /// 名字故意不叫 `CardHoverPreview`，避免被 `CardPreviewBus.ResolveOverlay` 的 `GetNodeOrNull` 误认。
        /// </summary>
        internal CardHoverPreview MemberPreview => _memberPreview;
        internal CardBadgePeek NestedPeek => _nested;
        private CardHoverPreview _memberPreview;

        /// <summary>成员命中槽 ↔ 镜像卡（几何轮询用；`ShowNear` 每次重建）。</summary>
        private readonly List<(Control Slot, CardUI Ui, CardInstance Area)> _slots = new();
        private Vector2? _dragStart;
        private int _scrollStart;
        private bool _dragging;
        internal bool HoldOpen => Visible && (_dragging || _memberPreview?.ClickPinned == true || _nested?.HoldOpen == true);
        private Control _hoverSlot;
        private ulong _previewGraceUntilMs;

        // ============================================================
        // 【2026-11-20·用户口径】面板内再开一层面板（嵌套 HOVER 窗）
        //
        // 场景（用户原话）：LC015 上有封印卡；把鼠标移到 **HOVER 区域里的 LC015** 身上、
        // 压住它的「封印区×N」时，要在**这层面板之上**再开一层"LC015 的封印区"列表，
        // 并且**原本那一层不许关**。
        //
        // 为什么必须另建实例而不是复用 `_stats`：复用同一实例＝`ShowNear` 会重写内容，
        // 原来那层就被换掉了（用户明确要求两层同时在场）。故本类自持一个**子实例**，
        // 树序在后、相对层 +1 ⇒ 画在父窗之上；父窗的收起域/命中域都把它算进来。
        //
        // 为什么面板内的胶囊不进 `CardBadges` 的全局轮询表：那张表只有**一个** `OnBadgeHover`
        // 出口，镜像卡注册进去会被当成"战场上的角标"，展开的就会是这一层本身（自己顶掉自己）。
        // 这里改用**本面板自己的几何轮询**（`TickNestedBadgeHover`）：胶囊的矩形就是唯一真源，
        // 与 `MemberUidAt` / `TickMemberHover` 同一套坐标口径。
        // ============================================================

        /// <summary>本面板的嵌套子窗（没有则 null）。只有一层时它就是 null。</summary>
        private CardBadgePeek _nested;

        /// <summary>嵌套子窗的开的是哪一类（换种类要重建内容）。</summary>
        private CardBadgeKind _nestedKind = CardBadgeKind.Seal;

        /// <summary>离开胶囊 → 移到子窗 的过渡宽限（毫秒）：两层之间有 8px 间隙 + 卡面上缘。</summary>
        private const ulong NestedGraceMs = 160UL;
        private ulong _nestedGraceUntilMs;

        /// <summary>
        /// 本实例是不是"嵌套子窗"。子窗的层级、独占语义都与顶层不同：
        ///  · 层级挂**相对 +1**（跟着父窗走，画在它之上），而不是浮层带的绝对 830；
        ///  · **不声明/不释放** `CardPreviewBus` 独占 —— 独占属于顶层那次展开，
        ///    子窗收起时若释放，父窗还开着却已经失去独占，战场整卡浮层会直接盖到父窗上。
        /// </summary>
        public bool IsNested { get; set; }
        internal bool BrowseOnly { get; set; }
        private bool CanShowFace(CardInstance card)
            => !card.IsHidden && !(BrowseOnly && card.IsPlanFaceDown);

        /// <summary>
        /// 【2026-10-19 用户口径】"效果可激活时高亮要正常显示"——**探针由视图注入**，面板只负责画。
        ///
        /// 为什么必须是探针：成员卡被折叠成角标后，场上那张原 `CardUI` 是 `Visible=false`，
        /// 视图算出来的绿框谁也看不见；而面板里是**新建的镜像 `CardUI`**，不会继承任何状态。
        /// 判定真源留在视图（单机 `Arena.IsCardActivatableForUi` / 联机 `ArenaOl.IsCardActivatableForUi`，
        /// 与场上高亮同一实现），面板不复制规则、不写 Model。
        /// null ⇒ 一律不高亮（建面板时忘记注入会表现为"面板里没有绿框"，而不是乱画）。
        /// </summary>
        public Func<CardInstance, bool> ActivatableProbe;
        public Action<CardUI, CardInstance> PrepareCard;

        private bool _mouseInside;
        private Control _host;
        /// <summary>上一次左键按下的成员 UID 与时刻（自持双击判定用，0＝无）。</summary>
        private string _lastClickUid;
        private ulong _lastClickMs;

        /// <summary>当前面板依附的宿主卡（视图做"鼠标是否还在宿主上"判定用）。</summary>
        public Control Host => _host;

        public override void _Ready()
        {
            // 顶层：浮层带的绝对层（830）。子窗：**相对**父窗 +1，跟着父窗一起被面板/面板外的东西压住。
            if (IsNested)
            {
                ZAsRelative = true;
                ZIndex = 1;
            }
            else
            {
                ZAsRelative = false;
                ZIndex = Layers.CardHoverPreview;
            }
            MouseFilter = MouseFilterEnum.Stop;
            Visible = false;

            _panel = new PanelContainer();
            _panel.AddThemeStyleboxOverride("panel", BuildStyle());
            AddChild(_panel);
            _panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            _column = new VBoxContainer();
            _column.AddThemeConstantOverride("separation", 4);
            _panel.AddChild(_column);

            // 标题：明确"这一排是封印卡还是附属卡"（两者来自不同区域，不混排）
            _title = new Label
            {
                MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            _title.AddThemeFontSizeOverride("font_size", 12);
            _title.AddThemeColorOverride("font_color", UITheme.Gold);
            _column.AddChild(_title);

            // 卡面横排区：**只开横向滚动**（竖向禁用）。滚动条位于卡片外侧底部，
            // 鼠标可拖动左右滑；面板的 `ContainsGlobalPoint` 用 `GetGlobalRect()`，
            // 已经覆盖滚动条区域 ⇒ 拖滚动条不会被 `TickBadgePeek` 判成"鼠标离开"而收起。
            _scroll = new ScrollContainer
            {
                HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
                VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsVertical = SizeFlags.ShrinkBegin,
            };
            _column.AddChild(_scroll);
            UITheme.ApplyScrollBar(_scroll.GetHScrollBar());

            _row = new HBoxContainer();
            _row.AddThemeConstantOverride("separation", (int)Gap);
            _scroll.AddChild(_row);

            MouseEntered += () => _mouseInside = true;
            MouseExited += () => { _mouseInside = false; };

            // 【2026-10-21】成员浮层：挂在**面板自身**（不是 `_row`/`_scroll`），否则会被 ScrollContainer 裁掉。
            // ZIndex=1（相对）⇒ 画在面板之上，且不会跑出 830 那条浮层带。
            _memberPreview = new CardHoverPreview
            {
                ProtectedPopover = GetProtectedPopover,
                Name = "BadgeMemberPreview",
                // 【2026-10-22·用户口径】浮层尺寸与其它区域**完全一致**（260×364 / 地区卡横版 364×260）。
                // 此前是 0.72x（187×262），用户反馈"偏小"。面板内的小卡只有 0.55x，但浮层本就是"看大图"，
                // 不该按面板比例缩水；越界由 `ComputeFramePosition` 统一钳制在视口内，不会超出屏幕。
                PreviewScale = 1f,
                ZAsRelative = true,
                ZIndex = 1,
            };
            AddChild(_memberPreview);
        }

        /// <summary>面板范围是否包含该全局点（供视图判断"鼠标是否还在展开区内"）。
        /// 【2026-10-21】域 = 面板 **∪ 成员浮层**：浮层通常落在面板矩形**之外**，不并进来的话，
        /// 鼠标停在浮层上超过 0.25s 面板就会连浮层一起收起（表现为"刚看到卡面就闪没了"）。</summary>
        public bool ContainsGlobalPoint(Vector2 globalPos)
        {
            if (!Visible) return false;
            if (GetGlobalRect().Grow(4f).HasPoint(globalPos)) return true;
            if (_memberPreview != null && _memberPreview.IsShowing
                && (_memberPreview.ContainsGlobalPoint(globalPos) || _memberPreview.GetFrameGlobalRect().Grow(4f).HasPoint(globalPos))) return true;
            // 【2026-11-20】嵌套子窗（含它自己的成员浮层）也算本窗的域：
            // 鼠标移到子窗上时父窗必须保持打开 —— 这正是用户要的"新窗打开不能关掉原本那层"。
            if (_nested != null && GodotObject.IsInstanceValid(_nested) && _nested.ContainsGlobalPoint(globalPos))
                return true;
            return false;
        }

        /// <summary>
        /// 【PM 选卡 · 2026-11-14 用户口径】当前展开面板里，该全局点压中的**成员实例 UID**（没压中返回 null）。
        ///
        /// 为什么必须由面板自己回答：附属区 / 封印区 / 墓地区 / 资产区里的卡一旦被折叠成角标或堆叠，
        /// 场上就没有它们的命中矩形了（`ArenaOl.PickPmDirectUidAt` 只看 `_cardUIMap`，那些卡的
        /// `CardUI` 是 `Visible=false` 甚至根本没建）⇒ PM 面板的「选卡」永远填不上这几处的卡。
        /// 而在本面板里它们是**真 `CardUI` + 自持命中槽**，几何就是唯一真源。
        ///
        /// 只读查询：不触发任何 pick/activate 出口（PM 拾取态下由 `_Input` 全权处理点击，
        /// 面板自己的 `HandleMemberInput` 收不到事件，也不会重复填一次）。
        /// </summary>
        public string MemberUidAt(Vector2 globalPos)
        {
            if (!Visible || _slots.Count == 0) return null;
            // 【2026-11-20】子窗在本窗之上 ⇒ 先问子窗（它压住的那块才算它的）。
            if (_nested != null && GodotObject.IsInstanceValid(_nested) && _nested.Visible)
            {
                string nestedUid = _nested.MemberUidAt(globalPos);
                if (!string.IsNullOrEmpty(nestedUid)) return nestedUid;
            }
            for (int i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i].Slot;
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                if (!slot.GetGlobalRect().Grow(2f).HasPoint(globalPos)) continue;
                return _slots[i].Ui?.Instance?.UID ?? _slots[i].Area?.UID;
            }
            return null;
        }

        /// <summary>
        /// 【2026-10-21】面板内成员的悬浮判定（视图每帧调用一次，传当前鼠标全局坐标）。
        ///
        /// 为什么是几何轮询而不是 `MouseEntered/MouseExited`：
        ///  ① 成员在 `ScrollContainer` 里，**滚动不产生鼠标事件** ⇒ 事件驱动会漏（浮层停在旧卡上）；
        ///  ② 镜像 `CardUI` 是 `MouseFilter=Ignore`（历史事故的修法，不能改回 Stop），命中由 slot 收；
        ///  ③ 浮层本身也不吃鼠标 ⇒ 鼠标移到浮层上时 slot 必然收到 `Exited`，纯事件驱动必然闪断。
        /// </summary>
        public void TickMemberHover(Vector2 mouse)
        {
            if (!Visible || _memberPreview == null || _memberPreview.ClickPinned || _dragging) return;

            // ⓪ 【2026-11-20】面板内镜像卡自己的「封印区 / 附属区」胶囊：压住就在本窗之上再开一层
            bool onPill = TickNestedBadgeHover(mouse);

            // ① 鼠标落在嵌套子窗（含它的成员浮层）上 ⇒ 本窗让位：收起成员浮层，轮询交给子窗
            if (_nested != null && GodotObject.IsInstanceValid(_nested) && _nested.Visible
                && (_nested.HoldOpen || _nested.ContainsGlobalPoint(mouse)))
            {
                HideMemberPreviewNow();
                _nested.TickMemberHover(mouse);
                return;
            }

            // ② 指针正压在胶囊上：这是"再展开一层"的动作，不弹整卡浮层（两件事会互相抢焦点）
            if (onPill) { HideMemberPreviewNow(); return; }

            // ④ 命中哪个成员槽
            Control hit = null;
            for (int i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i].Slot;
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                if (slot.GetGlobalRect().Grow(2f).HasPoint(mouse)) { hit = slot; break; }
            }

            // 真实卡槽优先，预览边缘与相邻槽相交时也能切卡。
            if (hit == null && _memberPreview.ContainsGlobalPoint(mouse)) { _previewGraceUntilMs = 0; return; }
            if (ReferenceEquals(hit, _hoverSlot) && (hit == null || _memberPreview.IsShowing)) return;   // 没换人（每帧都重建浮层会闪）

            // ⑤ 离开：留 120ms 宽限（鼠标斜穿 slot→浮层 的间隙）
            if (hit == null)
            {
                if (_hoverSlot != null && _memberPreview.IsShowing)
                {
                    ulong now = Time.GetTicksMsec();
                    if (_previewGraceUntilMs == 0) { _previewGraceUntilMs = now + MemberHoverGraceMs; return; }
                    if (now < _previewGraceUntilMs) return;
                }
                _hoverSlot = null;
                _previewGraceUntilMs = 0;
                _memberPreview.HidePreview();
                return;
            }

            _hoverSlot = hit;
            _previewGraceUntilMs = 0;
            ShowMemberPreview(hit);
        }

        /// <summary>收起成员整卡浮层（清记账 + 清宽限；没在显示时也安全）。</summary>
        private void HideMemberPreviewNow()
        {
            _hoverSlot = null;
            _previewGraceUntilMs = 0;
            _memberPreview?.HidePreview();
        }

        /// <summary>两类胶囊的固定遍历顺序（每帧都要用 ⇒ 不每次 new 数组）。</summary>
        private static readonly CardBadgeKind[] NestedKinds = { CardBadgeKind.Seal, CardBadgeKind.Attach };

        /// <summary>
        /// 【2026-11-20·用户口径】本面板内镜像卡的「封印区×N / 附属区×N」胶囊悬停判定（几何轮询）。
        ///
        /// 返回 true ＝ 指针正压在某颗胶囊上（调用方据此**不**弹成员整卡浮层）。
        /// 命中时：在**那张镜像卡的上方**开/保持一层子窗，列它自己的封印/附属；
        /// 离开且没进子窗 ⇒ 等 <see cref="NestedGraceMs"/> 后收起子窗。
        /// **父窗自始至终不动** —— 用户明确要求"新窗打开时不能关掉原本那层"。
        ///
        /// 为什么轮询而不是事件：镜像卡是 `MouseFilter=Ignore`（`CardUI._Ready` 又强制 Stop，
        /// 建完被压回 Ignore），胶囊本身也是纯视觉 ⇒ 两者都收不到 `mouse_entered`；
        /// 而且胶囊位置由 `CardBadges` 的排版决定，滚动/重建后会变，只能每帧按矩形问。
        /// </summary>
        private bool TickNestedBadgeHover(Vector2 mouse)
        {
            CardUI hitUi = null;
            CardBadgeKind hitKind = CardBadgeKind.Seal;

            for (int i = 0; i < _slots.Count; i++)
            {
                var ui = _slots[i].Ui;
                var slot = _slots[i].Slot;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                if (ui.IsInsideTree() && !ui.IsVisibleInTree()) continue;
                // 先判"指针在这张卡上"再取胶囊：每帧只对**一张**卡做节点查找（11 张卡 × 2 类 × 60fps
                // 的 `GetNodeOrNull` 没必要），语义也更准 —— 胶囊本来就长在卡面里。
                if (!slot.GetGlobalRect().Grow(2f).HasPoint(mouse)) continue;

                for (int k = 0; k < NestedKinds.Length; k++)
                {
                    var pill = CardBadges.GetRelationPill(ui, NestedKinds[k]);
                    if (pill == null || !GodotObject.IsInstanceValid(pill) || !pill.Visible) continue;
                    if (!CardLayoutHelper.VisualGlobalRect(pill).Grow(1f).HasPoint(mouse)) continue;
                    hitUi = ui;
                    hitKind = NestedKinds[k];
                    break;
                }
                break;   // 指针只可能压在一张卡上（槽位互不重叠）
            }

            ulong now = Time.GetTicksMsec();

            if (hitUi != null)
            {
                _nestedGraceUntilMs = 0;
                OpenNested(hitUi, hitKind);
                return true;
            }

            if (_nested == null || !GodotObject.IsInstanceValid(_nested) || !_nested.Visible) return false;

            // 指针进了子窗（或子窗的成员浮层）⇒ 保活
            if (_nested.HoldOpen || _nested.ContainsGlobalPoint(mouse)) { _nestedGraceUntilMs = 0; return false; }

            // 指针还在**子窗的宿主卡**上（从胶囊往上挪到子窗，必然要穿过卡面上缘）⇒ 也保活。
            // 不认这一条的话，8px 间隙 + 半张卡面的路程会让子窗在过渡途中被收掉（表现就是"刚开就闪没"）。
            if (_nested.Host != null && GodotObject.IsInstanceValid(_nested.Host)
                && CardLayoutHelper.VisualGlobalRect(_nested.Host).Grow(8f).HasPoint(mouse))
            {
                _nestedGraceUntilMs = 0;
                return false;
            }

            if (_nestedGraceUntilMs == 0) { _nestedGraceUntilMs = now + NestedGraceMs; return false; }
            if (now < _nestedGraceUntilMs) return false;
            _nestedGraceUntilMs = 0;
            _nested.HideNow();
            return false;
        }

        internal static List<CardInstance> MembersOf(CardInstance inst, CardBadgeKind kind)
        {
            var members = new List<CardInstance>();
            if (kind == CardBadgeKind.Seal)
            {
                if (inst.SealedCards != null)
                    foreach (var s in inst.SealedCards)
                        if (s != null && ReferenceEquals(s.SealedBy, inst)) members.Add(s);
            }
            else
            {
                if (inst.AttachedCards != null)
                    foreach (var m in inst.AttachedCards)
                        if (m != null && ReferenceEquals(m.AttachedTo, inst)) members.Add(m);
            }
            return members;
        }

        /// <summary>在 `hostUi` 的上方开一层子窗，列它自己的封印/附属（父窗保持打开）。</summary>
        private void OpenNested(CardUI hostUi, CardBadgeKind kind)
        {
            var inst = hostUi?.Instance;
            if (inst == null) return;

            var members = MembersOf(inst, kind);
            if (members.Count == 0) { _nested?.HideNow(); return; }

            // 同一张卡、同一类已经开着 ⇒ 保持（每帧重建既会闪，也会把子窗里的成员浮层打断）
            if (_nested != null && GodotObject.IsInstanceValid(_nested) && _nested.Visible
                && ReferenceEquals(_nested.Host, hostUi) && _nestedKind == kind) return;

            _nestedKind = kind;
            EnsureNested();
            _nested.HideNow();     // 换卡 / 换类：旧内容作废（连它自己的子窗一起）
            _nested.ShowNear(hostUi,
                kind == CardBadgeKind.Seal ? "封印卡" : "附属卡",
                members, _onPick, _onActivate);
        }

        /// <summary>取/建嵌套子窗（只建一次；层级与独占语义见 `IsNested`）。</summary>
        private void EnsureNested()
        {
            if (_nested != null && GodotObject.IsInstanceValid(_nested)) return;
            _nested = new CardBadgePeek
            {
                Name = "NestedBadgePeek",
                IsNested = true,
                BrowseOnly = BrowseOnly,
                PrepareCard = PrepareCard,
                ActivatableProbe = ActivatableProbe,   // 子窗里的卡同样要能看出"可发动"
            };
            AddChild(_nested);
        }

        /// <summary>在命中槽旁弹出该槽对应成员的完整卡面（锚点＝槽的真实矩形，横置卡已是 (卡高,卡宽)）。</summary>
        private void ShowMemberPreview(Control slot)
        {
            if (_memberPreview == null) return;
            for (int i = 0; i < _slots.Count; i++)
            {
                if (!ReferenceEquals(_slots[i].Slot, slot)) continue;
                var inst = _slots[i].Ui?.Instance ?? _slots[i].Area;
                if (inst == null || !CanShowFace(inst)) { _memberPreview.HidePreview(); return; }
                _memberPreview.ShowFor(inst, slot.GetGlobalRect(), this, PreviewSide.Right);
                return;
            }
        }

        private Rect2 GetProtectedPopover()
        {
            Rect2 bounds = GetGlobalRect().Merge(_panel.GetGlobalRect());
            for (Node parent = GetParent(); parent is CardBadgePeek peek; parent = parent.GetParent())
                bounds = bounds.Merge(peek.GetGlobalRect()).Merge(peek._panel.GetGlobalRect());
            return bounds;
        }

        /// <summary>
        /// 展开：在 host 旁边列出 members（**单行横向**，一次最多看 11.5 张；
        /// 更多时靠卡片外侧底部的横向滚动条左右滑，不再截断，也不再显示"…（共 N 张）"）。
        /// </summary>
        /// <param name="title">标题（"封印卡" / "附属卡" / "资产" / "墓地"），一次只列一种来源。</param>
        /// <param name="onPick">单击：置选中（不提交）。</param>
        /// <param name="onActivate">双击：发动激活能力（由调用方走既有双击链路）。</param>
        public void ShowNear(Control host, string title, IReadOnlyList<CardInstance> members,
                             Action<string> onPick, Action<CardUI> onActivate)
        {
            if (host == null || !GodotObject.IsInstanceValid(host) || members == null || members.Count == 0) return;

            int scroll = Visible && _host == host ? _scroll.ScrollHorizontal : 0;
            if (_host != host) _pendingAssetTaps.Clear();
            _host = host;
            _onPick = onPick;
            _onActivate = onActivate;
            _title.Text = title ?? string.Empty;
            _title.Visible = !string.IsNullOrEmpty(title);

            // 【2026-10-21】重建面板前：清空轮询表、收起成员浮层（否则会残留上一批卡的浮层）
            // 【2026-11-20】嵌套子窗也一并收起：它列的成员属于上一批卡，留着就是脏数据。
            _nested?.HideNow();
            _nestedGraceUntilMs = 0;
            _slots.Clear();
            _hoverSlot = null;
            _previewGraceUntilMs = 0;
            _memberPreview?.HidePreview();

            foreach (Node child in _row.GetChildren())
            {
                _row.RemoveChild(child);
                child.QueueFree();
            }

            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            PackedScene areaScene = null;
            float scale = CardScale;
            foreach (var member in members)
                if (member != null && CanShowFace(member) && member.Counters?.Count > 0)
                {
                    scale = .75f;
                    break;
                }
            float cardW = CardLayoutHelper.CARD_WIDTH * scale;
            float cardH = CardLayoutHelper.CARD_HEIGHT * scale;
            float contentWidth = 0f;

            // 【2026-10-19】不再按视口截断：**全部成员都造出来**，超出部分由横向滚动条查看。
            for (int i = 0; i < members.Count; i++)
            {
                var inst = members[i];
                if (inst == null) continue;

                // 【2026-10-19】横置卡必须照实画成横的：旋转 90° 后视觉框换成 (卡高, 卡宽)。
                // 玩家正是靠"这张是横着的"判断本回合还能不能横置自己（JC020 引匕的代价就是横置自身），
                // 一律画成正立会直接把判断带偏。
                bool area = inst.AreaTemplate != null && CanShowFace(inst);
                bool tapped = inst.IsTapped;
                if (tapped) _pendingAssetTaps.Remove(inst.UID);
                else if (inst.CurrentZone == Script.Enums.CardZone.AssetZone)
                    tapped = _pendingAssetTaps.ContainsKey(inst.UID);
                float slotW = tapped ? cardH : cardW;
                float slotH = tapped ? cardW : cardH;
                var slotSize = area ? new Vector2(cardH, cardW) : new Vector2(slotW, slotH);

                // 命中槽：**点击/双击由槽自己收回调**，里面的 CardUI 只负责画。
                // 不能让 CardUI 自己收（旧实现就是）：它的 `_Ready` 把 MouseFilter 强制成 Stop、
                // 还自带 `OnGuiInput`（附属卡双击会 emit 一个没人订阅的 `AttachmentDoubleClicked`），
                // 更要命的是 `MouseEntered` 会向 `CardPreviewBus` 申请**整卡预览**——那张预览与本面板
                // 同层(830)却后建，直接盖住面板；鼠标落点随之变成"在预览上"，面板 0.25s 后被判成
                // "鼠标离开"自动收起 ⇒ 用户看到的就是"点一下窗口就关了"。
                var slot = new Control
                {
                    CustomMinimumSize = slotSize,
                    MouseFilter = MouseFilterEnum.Stop,
                };
                _row.AddChild(slot);
                contentWidth += slotSize.X + Gap;

                if (area)
                {
                    areaScene ??= ResourceLoader.Load<PackedScene>("res://Scenes/UI/AreaCardUI.tscn");
                    if (areaScene == null) continue;
                    var areaUi = areaScene.Instantiate<AreaCardUI>();
                    slot.AddChild(areaUi);
                    areaUi.Setup(inst.AreaTemplate, inst.UID);
                    areaUi.SetFace(true);
                    ArenaOl.BindMirror(areaUi,inst.UID);
                    areaUi.SetRestVisualScale(scale);
                    if (inst.Counters != null)
                    {
                        areaUi.UpdateDestroyed(inst.Counters.TryGetValue("毁灭标志", out int destroyed) && destroyed > 0);
                        if (inst.Counters.TryGetValue("时间标志", out int time)) areaUi.UpdateTimeMark(time);
                    }
                    areaUi.MouseFilter = MouseFilterEnum.Ignore;
                    _slots.Add((slot, null, inst));
                    slot.GuiInput += ev => HandleMemberInput(ev, inst.UID, null);
                    continue;
                }

                if (scene == null) continue;
                var ui = scene.Instantiate<CardUI>();
                ui.CanDrag = false;
                ui.FreezeSmoothMove = true;
                slot.AddChild(ui);
                // 旋转/缩放都以左上角为基准，槽尺寸即"视觉包围盒"，命中区与画面天然一致
                ui.PivotOffset = Vector2.Zero;
                ui.Scale = new Vector2(scale, scale);
                if (PrepareCard != null) PrepareCard(ui, inst);
                else ui.Setup(inst);
                ui.SetFace(CanShowFace(inst));
                ArenaOl.BindMirror(ui,inst.UID);
                slot.MouseEntered += () => ui.SetMirrorHover(true);
                slot.MouseExited += () => ui.SetMirrorHover(false);
                // 【2026-11-01 用户口径】面板里的卡必须与玩家地区内的卡**显示一致**：
                // 指示物（`时间标志×1`）与「封印区×N / 附属区×N」角标都要画出来。
                // 这些镜像卡只作展示 ⇒ `registerHover: false`：不在面板内部再登记一层角标悬停
                // （否则鼠标扫过面板里的胶囊会又开一个面板，把当前面板顶掉）。
                if (CanShowFace(inst)) CardBadges.ApplyFor(ui, inst, registerHover: false);
                // 【2026-10-19】可发动绿框：折叠成角标后，这是玩家唯一能看出"这张现在能发动"的地方
                ui.SetActivatableHighlight(ActivatableProbe?.Invoke(inst) == true);
                SetMemberPose(ui, tapped, cardH);
                // **最后**再压 MouseFilter：`CardUI._Ready`（AddChild 时执行）会把它设回 Stop。
                ui.MouseFilter = MouseFilterEnum.Ignore;

                // 【2026-10-21】登记"命中槽 ↔ 镜像卡"，供 `TickMemberHover` 做几何轮询。
                // 注意：**不改**上面的 `slot.GuiInput` 与 `ui.MouseFilter = Ignore`
                // （`BadgePeekTests` 逐字断言这两行，且改回 Stop 会重演"点一下就关窗"的历史事故）。
                _slots.Add((slot, ui, null));

                string uid = inst.UID;
                var capturedUi = ui;
                slot.GuiInput += ev => HandleMemberInput(ev, uid, capturedUi);
            }

            // 短列表贴合内容，长列表按可视张数和视口限宽。
            if (_pendingAssetTaps.Count > 0)
            {
                foreach (var uid in new List<string>(_pendingAssetTaps.Keys))
                    if (!_slots.Exists(entry => entry.Ui?.Instance?.UID == uid &&
                        entry.Ui.Instance.CurrentZone == Script.Enums.CardZone.AssetZone))
                        _pendingAssetTaps.Remove(uid);
            }
            LayoutNear(host, cardW, cardH, contentWidth, scroll);
        }

        private static void SetMemberPose(CardUI ui, bool tapped, float cardH)
        {
            if (tapped)
            {
                ui.SetTapped(true);
                ui.SnapRotation(90f);
                ui.Position = new Vector2(cardH, 0);
            }
            else
            {
                ui.SetTapped(false);
                ui.SnapRotation();
                ui.Position = Vector2.Zero;
            }
        }

        // 只改展开面板内的镜像，绝不提前改实例横置状态或费用。
        private readonly Dictionary<string, (string Intent, ulong Until)> _pendingAssetTaps = new();
        internal bool AwaitingTap(string uid) => _pendingAssetTaps.ContainsKey(uid);

        internal void PreviewAssetTap(string uid, string intent)
        {
            if (!Visible || BrowseOnly || string.IsNullOrEmpty(intent)) return;
            foreach (var entry in _slots)
            {
                var ui = entry.Ui;
                if (ui?.Instance?.UID != uid || ui.Instance.CurrentZone != Script.Enums.CardZone.AssetZone) continue;
                if (!ui.Instance.IsTapped) _pendingAssetTaps[uid] = (intent, Time.GetTicksMsec() + 3000);
                ResizeAsset(entry.Slot, ui, true);
                return;
            }
        }

        internal void ReconcileAssetTaps(string rejected = null)
        {
            if (_pendingAssetTaps.Count == 0) return;
            foreach (var entry in _slots)
            {
                var ui = entry.Ui;
                if (ui?.Instance == null || !_pendingAssetTaps.TryGetValue(ui.Instance.UID, out var pending)) continue;
                if (!ui.Instance.IsTapped && pending.Intent != rejected && Time.GetTicksMsec() < pending.Until) continue;
                _pendingAssetTaps.Remove(ui.Instance.UID);
                if (ui.IsTapped != ui.Instance.IsTapped) ResizeAsset(entry.Slot, ui, ui.Instance.IsTapped);
            }
        }

        private void ResizeAsset(Control slot, CardUI ui, bool tapped)
        {
            if (!GodotObject.IsInstanceValid(_host)) return;
            float w = CardLayoutHelper.CARD_WIDTH * ui.Scale.X;
            float h = CardLayoutHelper.CARD_HEIGHT * ui.Scale.Y;
            SetMemberPose(ui, tapped, h);
            slot.CustomMinimumSize = tapped ? new Vector2(h, w) : new Vector2(w, h);
            float width = 0;
            foreach (var item in _slots) width += item.Slot.CustomMinimumSize.X + Gap;
            LayoutNear(_host, w, h, width, _scroll.ScrollHorizontal);
        }

        private void LayoutNear(Control host, float cardW, float cardH, float contentWidth, int scroll)
        {
            var viewport = GetViewportRect().Size;
            float visibleW = Mathf.Min(viewport.X - 24f, VisibleCards * (cardW + Gap) - Gap);
            visibleW = Mathf.Min(visibleW, Mathf.Max(contentWidth - Gap, _title.GetCombinedMinimumSize().X));
            float rowH = cardH + ScrollBarH;            // 卡面 + 底部横向滚动条
            _scroll.CustomMinimumSize = new Vector2(visibleW, rowH);
            _scroll.ScrollHorizontal = scroll;
            float titleH = _title.Visible ? _title.GetCombinedMinimumSize().Y : 0f;
            float sep = _title.Visible ? 4f : 0f;       // 与 `_column` 的 separation 一致
            Vector2 want = new Vector2(visibleW + Pad * 2f, titleH + sep + rowH + Pad * 2f);
            // 锚点取宿主的**视觉**包围盒（横置卡是旋转后的 AABB）：
            // 用 `GlobalPosition + Size` 会把面板按"未旋转矩形"摆到横置卡的右侧、偏出一大截。
            Rect2 hostRect = CardLayoutHelper.VisualGlobalRect(host);
            float x = hostRect.GetCenter().X - want.X / 2f;
            float y = hostRect.Position.Y - want.Y - 8f;                 // 优先放上方
            if (y < 4f) y = hostRect.End.Y + 8f;                         // 上方放不下 → 下方
            x = Mathf.Clamp(x, 4f, Math.Max(4f, viewport.X - want.X - 4f));
            y = Mathf.Clamp(y, 4f, Math.Max(4f, viewport.Y - want.Y - 4f));

            // 【2026-11-20】位置用**全局坐标**写：顶层父节点（ArenaOl）在原点、无缩放时与 `Position` 等价，
            // 但嵌套子窗的父节点是**上一层浮窗**（不在原点）⇒ 写 `Position` 会整体偏移到父窗坐标系里。
            GlobalPosition = new Vector2(x, y);
            Size = want;
            Visible = true;
        }

        internal bool HitOverflow(Vector2 point)
        {
            foreach (var entry in _slots)
                if (entry.Ui != null && entry.Slot.GetGlobalRect().HasPoint(point))
                    return BattleCounters.HitOverflow(entry.Ui, point);
            return false;
        }

        /// <summary>
        /// 面板内成员的鼠标输入（**由命中槽转发**，不是 `CardUI` 自己）：
        ///  · 双击 ⇒ `onActivate`（发动激活能力）；单击 ⇒ `onPick`（只置选中、不提交）。**单击不关面板**。
        ///
        /// 双击判定不能只看事件上的 `DoubleClick`：该标记由 Godot 在 **GUI 分发**阶段置位，而单机
        /// `Arena._Input` / 联机 `ArenaOl._Input` 先于 Control `_GuiInput` 执行，命中场上卡时会
        /// `AcceptEvent()` 把左键整条吞掉 ⇒ 两次按下都到不了这里。故再叠一层**自持时间窗**
        /// （同一张卡、两次按下 ≤ `DoubleClickMs`），与 `Arena.TryHandleHandActivationDoubleClick` 同口径。
        /// </summary>
        private void HandleMemberInput(InputEvent ev, string uid, CardUI capturedUi)
        {
            // 把镜像槽的点击、拖动和滚轮统一转回卡面坐标，兼容横置与缩放。
            if (capturedUi != null && ev is InputEventMouse &&
                capturedUi.GetNodeOrNull<BattleCounters>("__CardCounters") is { HasOverflow: true } counters)
            {
                using var local = ev.XformedBy(capturedUi.GetTransform().AffineInverse());
                if (counters.HandleInput(local))
                {
                    AcceptEvent();
                    return;
                }
            }
            if (ev is InputEventMouseMotion motion && _dragStart is Vector2 start)
            {
                float dx = motion.GlobalPosition.X - start.X;
                if (!_dragging && Mathf.Abs(dx) < 8) return;
                _dragging = true;
                HideMemberPreviewNow();
                _scroll.ScrollHorizontal = _scrollStart - Mathf.RoundToInt(dx);
                return;
            }
            if (ev is not InputEventMouseButton mb || mb.ButtonIndex != MouseButton.Left) return;
            if (mb.Pressed)
            {
                // 触屏首次按下可能早于悬停轮询。沿用预览自己的按下/松开判定，拖动仍取消固定。
                if (!BrowseOnly && !mb.DoubleClick && !_memberPreview.ClickPinned && _memberPreview.SourceUid != uid)
                {
                    var slot = _slots.Find(entry => (entry.Ui?.Instance ?? entry.Area)?.UID == uid).Slot;
                    if (slot != null)
                    {
                        _hoverSlot = slot;
                        ShowMemberPreview(slot);
                        _memberPreview.HandlePin(mb);
                    }
                }
                _dragging = false;
                var bar = _scroll.GetHScrollBar();
                if (!mb.DoubleClick && bar.MaxValue > bar.Page + 1)
                {
                    _dragStart = mb.GlobalPosition;
                    _scrollStart = _scroll.ScrollHorizontal;
                    return;
                }
            }
            else
            {
                bool clicked = _dragStart.HasValue && !_dragging;
                _dragging = false;
                _dragStart = null;
                if (!clicked) return;
            }

            if (BrowseOnly) return;
            ulong now = Time.GetTicksMsec();
            bool sameCard = _lastClickUid == uid && now - _lastClickMs <= DoubleClickMs;
            bool isDoubleClick = mb.DoubleClick || sameCard;

            // 【2026-10-19 诊断】"点了没反应"时必须能在日志上区分四种情形：
            // 面板没收到 → 收到了但判定成单击 → 判定成双击但出口为空 → 出口被门禁静默拒绝。
            Godot.GD.Print($"[CardBadgePeek] 成员左键：{uid} DoubleClick={mb.DoubleClick} sameCard={sameCard} " +
                           $"isDouble={isDoubleClick} onActivate={(_onActivate == null ? "null" : "set")} onPick={(_onPick == null ? "null" : "set")}");

            // 双击已消费 ⇒ 立刻清记账，避免"第三次点击"又被算成一次双击
            _lastClickUid = isDoubleClick ? null : uid;
            _lastClickMs = now;

            if (isDoubleClick)
            {
                // 双击＝发动激活能力（JC020 等被折叠的附属卡唯一入口）
                if (_onActivate == null)
                    Godot.GD.PrintErr($"[CardBadgePeek] 双击 {uid} 但面板未注入 OnActivate ⇒ 无任何动作（调用方装配问题）");
                _onActivate?.Invoke(capturedUi);
                return;
            }
            // 单击＝置选中（不提交）；没有选择窗时纯浏览
            _onPick?.Invoke(uid);
        }

        public void HideNow()
        {
            if (!Visible) return;
            _pendingAssetTaps.Clear();
            _dragStart = null;
            _dragging = false;
            _mouseInside = false;
            // 收起即清双击记账：否则"离开→立刻回来点同一张卡"会被误判成一次双击（假激活）
            _lastClickUid = null;
            // 【2026-11-20】嵌套子窗跟着一起收（它画在本窗之上，留着就是孤儿窗）
            _nested?.HideNow();
            _nestedGraceUntilMs = 0;
            Visible = false;
            // 【2026-10-21】成员浮层与轮询表一并清干净；并**释放独占**，让战场单卡浮层恢复可用。
            _memberPreview?.HidePreview();
            _slots.Clear();
            _hoverSlot = null;
            _previewGraceUntilMs = 0;
            // 【2026-11-20】子窗不持独占（独占属于顶层那次展开）⇒ 只有顶层收起才释放，
            // 否则"子窗收起、父窗还开着"的那一刻战场整卡浮层会盖回父窗上。
            if (!IsNested) CardPreviewBus.ReleaseExclusive(ExclusiveTag);
        }

        public bool IsOpen => Visible && _mouseInside;

        private static StyleBoxFlat BuildStyle()
        {
            var sb = new StyleBoxFlat
            {
                BgColor = new Color(UITheme.Panel, 0.97f),
                BorderColor = UITheme.Border,
            };
            sb.SetBorderWidthAll(UITheme.PanelStroke);
            sb.SetCornerRadiusAll(6);
            sb.SetContentMarginAll(Pad);
            return sb;
        }
    }
}
