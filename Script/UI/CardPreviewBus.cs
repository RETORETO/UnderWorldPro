using Godot;
using Script.Data.Cards;
using Script.Game.Entities;
using Script.Manager;

namespace Script.UI
{
    /// <summary>
    /// 【鼠标悬浮预览·总线】把"某个 `CardUI` 被鼠标悬浮"这件事，从 **CardUI**（散布在战场/手牌/牌库/
    /// 堆叠/调查窗等多处实例化，逐一订阅信号会碎成一地）**收口到一个注入点**：由当前视图
    /// （单机 `Arena` / 联机 `ArenaOl`）在就绪时 `Attach(判定, 浮层)` 一次即可全局生效。
    ///
    /// 分工（MVC 纪律）：
    ///  · **判定**＝由 View 传入，内部调用模型层单一真相源
    ///    `CovertInspectRule.CanViewerSeeCardFace(卡, 查看者)`（自己的卡/公开卡可看；对手手牌、对手暗藏者默认不可看；
    ///    **JC057 未横置且与被看暗藏者同地区**时授权可看）—— View 不重算规则；
    ///  · **浮层**＝`CardHoverPreview`（整张卡图的显示），只负责显示/隐藏。
    ///
    /// 未 `Attach`（例如没有战场视图的 headless/测试场景）→ 悬浮请求全部**静默忽略**（无副作用）。
    ///
    /// 【2026-10-21 重构·owner 语义】原实现有 3 组"按 UI 类型"的重载（`CardUI` / `CouncilCardUI` /
    /// `AreaCardUI`），新增卡种就要加重载，且 `EndHover(AreaCardUI)` **没有归属校验**（因为模板直连路径
    /// 不写 `overlay.Current`）⇒ 鼠标从地区卡快速移到另一张卡时，地区卡的 `MouseExited` 会把**新**浮层关掉。
    /// 现在统一到 `RequestHover(owner, ...)` / `EndHover(owner)`，归属按**引用**比对；旧重载全部保留为
    /// 薄包装（签名与行为不变，`P4CovertInspectTests` 直接调用它们）。
    /// </summary>
    public static class CardPreviewBus
    {
        /// <summary>当前视图注入的"该卡能否预览"判定（查看者视角已由视图固定）；null＝未接管。</summary>
        public static System.Func<CardInstance, bool> CanPreview;

        /// <summary>当前视图注入的悬浮浮层（整张卡图）。</summary>
        public static CardHoverPreview Overlay;

        /// <summary>
        /// 查看者玩家号（**实时**读取，不许在 `Attach` 时烧成常量）。
        ///
        /// 🔴 【2026-11-15·用户报障：座位2 悬浮**自己的**暗藏者弹「操作被服务端拒绝：当前没有悬浮检视许可」】
        /// 根因：`ArenaOl._Ready` 里装配本总线时 `_viewSeat` 还是字段默认值 **1**（真正座位由随后的
        /// `AttachSession/AttachLocalSeats → SwitchViewTo` 才写入）⇒ 座位 2 的客户端把查看者永久记成 1。
        /// 于是"判断能否预览"的委托（读实时 `_viewSeat`）与"要不要上行检视意图"的守卫（读本字段）
        /// **两套口径打架**：座位2 悬浮自己的暗藏者时，委托判"自己的卡 → 可预览"，
        /// 守卫却以为"控制者 2 ≠ 查看者 1 → 不是自己的卡"，于是给**自己的卡**上行 `InspectByHover`；
        /// 服务端 `PlayerActionService.InspectByHover` 明确拒绝"自己的悬浮不算敌方检视" ⇒ 弹窗。
        /// 修法：`Attach` 可以接收**取值委托**（`() => _viewSeat`），本属性每次读都问它一次，
        /// 换视角/晚绑定座位一律自动跟随；只有测试/旧调用点仍用常量（setter 会清掉委托）。
        /// </summary>
        public static int ViewerPlayerId
        {
            get => _viewerProvider != null ? _viewerProvider() : _viewerPlayerId;
            set { _viewerProvider = null; _viewerPlayerId = value; }
        }

        private static int _viewerPlayerId;
        private static System.Func<int> _viewerProvider;

        public static System.Action<CardInstance> AuthorizedHover;
        private static object _inspectionHoverOwner;
        private static string _inspectionHoverUid;

        public static void ReportAuthorizedHover(object owner, CardInstance card)
        {
            if (owner == null || card == null || AuthorizedHover == null || card.EffectiveControllerId == ViewerPlayerId
                || !(card.IsCovert || card.IsPlanFaceDown)) return;
            if (ReferenceEquals(owner, _inspectionHoverOwner) && _inspectionHoverUid == card.UID) return;
            _inspectionHoverOwner = owner; _inspectionHoverUid = card.UID;
            AuthorizedHover(card);
        }

        public static void EndInspectionHover(object owner)
        {
            if (!ReferenceEquals(owner, _inspectionHoverOwner)) return;
            _inspectionHoverOwner = null; _inspectionHoverUid = null;
        }

        /// <summary>
        /// 【2026-09·检视窗】"窗口内自带浮层"的节点名：**子窗口**（检视窗等）里挂一个同名 `CardHoverPreview`
        /// 子节点，悬浮该窗口内的卡时优先用它。原因（用户实测"检视窗内的卡悬浮UI偏离原本卡面有点远"）：
        ///  · 子窗口里的卡属于**窗口自己的视口**，`ui.GlobalPosition` 是窗口内容区坐标，
        ///    而主视口的浮层按主视口坐标定位 ⇒ 偏出整个窗口位置（几百像素）；
        ///  · 且 Godot 的 `Window` **永远渲染在所有 Control 之上** ⇒ 主视口浮层压在窗下，坐标修对也看不见。
        /// 找不到该子节点时**回退全局浮层**（战场/手牌等主视口场景行为逐字不变）。
        /// </summary>
        public const string WindowOverlayName = "CardHoverPreview";

        // ============================================================
        // 独占仲裁
        // ------------------------------------------------------------
        // 【2026-10-21】`CardBadgePeek`（悬浮展开的多卡面板）与本总线共用层 830：面板展开期间
        // 战场上的单卡浮层必须让位，否则浮层会盖住面板、把鼠标落点抢走（面板 0.25s 后误判"鼠标离开"自行收起）。
        // 旧实现靠"打开前 HidePreview() 一次"，但面板展开后鼠标再滑到别的卡上仍会弹 ⇒ 改用显式独占标记。
        // ============================================================
        private static string _exclusiveTag;

        /// <summary>某面板声明独占（例：`ClaimExclusive("BadgePeek")`）：期间战场单卡悬浮请求一律丢弃。</summary>
        public static void ClaimExclusive(string tag) => _exclusiveTag = tag;

        /// <summary>释放独占（只有持有者能释放，避免互相踩）。</summary>
        public static void ReleaseExclusive(string tag)
        {
            if (_exclusiveTag == tag) _exclusiveTag = null;
        }

        /// <summary>当前独占者（null＝无人独占）。诊断/测试用。</summary>
        public static string ExclusiveTag => _exclusiveTag;

        /// <summary>解析"该节点所属窗口自带的浮层"；没有则回退全局 `Overlay`。</summary>
        private static CardHoverPreview ResolveOverlay(Node node)
            => node?.GetWindow()?.GetNodeOrNull<CardHoverPreview>(WindowOverlayName) ?? Overlay;

        /// <summary>解析该浮层的"能否预览"判定：窗口自带浮层的专用判定优先，否则用总线全局判定。</summary>
        private static System.Func<CardInstance, bool> ResolvePredicate(CardHoverPreview overlay)
            => overlay?.CanPreviewOverride ?? CanPreview;

        /// <summary>由战场视图装配时调用（重复调用＝覆盖，后装配的视图生效）。</summary>
        public static void Attach(System.Func<CardInstance, bool> canPreview, CardHoverPreview overlay, int viewerPlayerId)
        {
            CanPreview = canPreview;
            Overlay = overlay;
            ViewerPlayerId = viewerPlayerId;
            GD.Print($"[CardPreviewBus] 悬浮预览已接管（查看者=玩家{viewerPlayerId}）");
        }

        /// <summary>
        /// 【2026-11-15】带**取值委托**的装配重载：查看者身份实时读取（战场视图传 `() => _viewSeat`）。
        ///
        /// 存在的理由：`ArenaOl._Ready` 装配本总线时座位还没绑定（字段默认 1，真座位由
        /// `AttachSession/AttachLocalSeats → SwitchViewTo` 稍后写入）。用常量装配会让座位 2 的客户端
        /// 永久把查看者当成 1 —— 表现为"悬浮自己的暗藏者却上行检视意图、被服务端合法拒绝"。
        /// </summary>
        public static void Attach(System.Func<CardInstance, bool> canPreview, CardHoverPreview overlay,
            System.Func<int> viewerProvider)
        {
            CanPreview = canPreview;
            Overlay = overlay;
            _viewerProvider = viewerProvider;
            _viewerPlayerId = 0;
            GD.Print($"[CardPreviewBus] 悬浮预览已接管（查看者=实时座位委托，当前 P{ViewerPlayerId}）");
        }

        /// <summary>视图离场时调用（`_ExitTree`），避免悬挂引用打到已释放节点。</summary>
        public static void Detach(CardHoverPreview overlay)
        {
            if (Overlay != overlay) return;
            CanPreview = null;
            Overlay = null;
            _viewerProvider = null;
            _viewerPlayerId = 0;
            AuthorizedHover = null;
            _inspectionHoverOwner = null; _inspectionHoverUid = null;
            _exclusiveTag = null;
        }

        // ============================================================
        // owner 版（新）
        // ============================================================

        /// <summary>请求显示某张卡（实例）的整卡图浮层。</summary>
        public static void RequestHover(object owner, CardInstance card, Rect2 anchorRect, PreviewSide side)
            => RequestHoverCore(owner, owner as Node, card, anchorRect, side, checkVisibility: true);

        /// <summary>请求显示某个模板（地区卡等没有实例的卡种）的整卡图浮层；公开信息，不走可见性判定。</summary>
        public static void RequestHover(object owner, BaseCardData template, Rect2 anchorRect, PreviewSide side,
            string instanceUid = null)
            => RequestTemplateCore(owner, owner as Node, template, anchorRect, side, instanceUid);

        /// <summary>结束悬浮：**只有归属者本人**能关掉浮层（防止快速切卡时把别人刚弹的浮层关掉）。</summary>
        public static void EndHover(object owner)
        {
            var overlay = owner as Node != null ? ResolveOverlay((Node)owner) : Overlay;
            if (overlay == null) return;
            if (owner != null && overlay.CurrentOwner != null && !ReferenceEquals(overlay.CurrentOwner, owner)) return;
            // 同 `EndHoverCore`：指针在浮层上/正在过桥 ⇒ 交给浮层自己收（牌库顶预览也走这条路）
            if (overlay.TryHoldOnPointerExit()) return;
            overlay.HidePreview();
        }

        /// <summary>无条件关闭（面板展开前、视图切换时用）。</summary>
        public static void HideAll() => Overlay?.HidePreview();

        /// <summary>
        /// 【2026-10-21】锚点跟随：悬浮卡**边放大边上浮**时（手牌最明显），浮层若只按 Enter 那一瞬的位置摆放
        /// 会明显"跟丢"。传入几何提供者后，浮层可见期间每帧按它重算位置；隐藏时自动解除。
        /// 归属校验同 `EndHover`（只有当前归属者能接管）。
        /// </summary>
        public static void TrackAnchor(object owner, System.Func<Rect2> provider)
        {
            if (owner == null || provider == null) return;
            var overlay = owner as Node != null ? ResolveOverlay((Node)owner) : Overlay;
            if (overlay == null) return;
            if (overlay.CurrentOwner != null && !ReferenceEquals(overlay.CurrentOwner, owner)) return;
            overlay.TrackAnchor(provider);
        }

        // ============================================================
        // 兼容重载（全部保留；内部已收口到 owner 版）
        // ============================================================

        /// <summary>`CardUI` 鼠标进入时调用。</summary>
        public static void RequestHover(CardUI ui)
        {
            if (ui == null) return;
            RequestHoverCore(ui, ui, ui.Instance, ui.GetVisualGlobalRect(), PreviewSide.Right, checkVisibility: true);
        }

        /// <summary>`CardUI` 鼠标离开时调用。</summary>
        public static void EndHover(CardUI ui) => EndHoverCore(ui, ui?.Instance);

        /// <summary>`CouncilCardUI`（秘社卡）鼠标进入时调用。判定与显示路径与 `CardUI` 完全一致。</summary>
        public static void RequestHover(CouncilCardUI ui)
        {
            if (ui == null) return;
            RequestHoverCore(ui, ui, ui.Instance, ui.GetVisualGlobalRect(), PreviewSide.Right, checkVisibility: true);
        }

        /// <summary>`CouncilCardUI`（秘社卡）鼠标离开时调用。</summary>
        public static void EndHover(CouncilCardUI ui) => EndHoverCore(ui, ui?.Instance);

        /// <summary>
        /// 【2026-10-20·用户口径】`AreaCardUI`（地区卡）鼠标进入时调用 —— 地区卡也要有"悬浮看整张卡图"，
        /// 与玩家卡/秘社卡同款体验（地区卡图是 560×400 横版，浮层会自动切成横版框）。
        /// <para>与卡牌的差别：地区卡持有的是**模板**（`AreaCardData`）而非 `CardInstance`，
        /// 因此**没有**"能否查看"的规则判定（地区是公开信息，不存在信息隔离），直接走模板直连预览。</para>
        /// </summary>
        public static void RequestHover(AreaCardUI ui)
        {
            if (ui == null) return;
            RequestTemplateCore(ui, ui, ui.Data, ui.GetVisualGlobalRect(), PreviewSide.Right, ui.InstanceUid);
        }

        /// <summary>`AreaCardUI`（地区卡）鼠标离开时调用。归属校验由 `EndHoverCore` 统一做。</summary>
        public static void EndHover(AreaCardUI ui) => EndHoverCore(ui, null);

        // ============================================================
        // 内核
        // ============================================================

        internal static void RefreshHoveredCard(CardHoverPreview overlay, Control hovered)
        {
            if (overlay.ClickPinned || _exclusiveTag != null) return;
            for (Node node = hovered; node is Control; node = node.GetParent())
            {
                if (ReferenceEquals(node, overlay.CurrentOwner)) return;
                if (node is not (CardUI or AreaCardUI or CouncilCardUI)) continue;
                if (ResolveOverlay(node) != overlay) return;
                // 重新走卡片原有的翻面、区域策略和可见性检查。
                overlay.HidePreview();
                switch (node)
                {
                    case CardUI card: card.OnMouseEnteredPreview(); break;
                    case AreaCardUI area: area.OnMouseEnteredPreview(); break;
                    case CouncilCardUI council: council.OnMouseEnteredPreview(); break;
                }
                return;
            }
        }

        private static void RequestHoverCore(object owner, Node sourceNode, CardInstance card, Rect2 anchorRect,
            PreviewSide side, bool checkVisibility)
        {
            if (owner == null) return;
            var overlay = ResolveOverlay(sourceNode);
            if (overlay?.ClickPinned == true) return;
            if (card == null) { overlay?.HidePreview(); return; }   // 隐藏占位（对手手牌/牌库）→ 直接收
            if (overlay == null) return;                            // 未接管：不弹（无副作用）

            if (_exclusiveTag != null) return;   // 面板独占期间：战场单卡浮层让位

            if (checkVisibility)
            {
                var predicate = ResolvePredicate(overlay);
                if (predicate == null) return;
                if (!predicate(card))
                {
                    // 不允许查看（对手手牌 / 对手暗藏者且无 JC057 授权）→ 不弹
                    overlay.HidePreview();
                    return;
                }
            }

            // 【2026-11-20·用户口径】总线驱动的**单卡悬浮窗**才允许"指针停在浮层上就不关"：
            // 卡与浮层之间隔 12px、且浮层自身 `MouseFilter=Ignore` ⇒ 从卡面滑向浮层的那一刻
            // 卡的 `MouseExited` 必然先到，不加这一条就必然"手指刚移过去就没了"。
            // `CardBadgePeek` 的成员浮层走 `ShowFor` 直连、从不经过这里，语义保持原样。
            overlay.KeepOpenWhilePointerInside = true;
            ReportAuthorizedHover(owner, card);
            overlay.ShowFor(card, anchorRect, owner, side);
        }

        private static void RequestTemplateCore(object owner, Node sourceNode, BaseCardData template, Rect2 anchorRect,
            PreviewSide side, string instanceUid = null)
        {
            if (owner == null) return;
            var overlay = ResolveOverlay(sourceNode);
            if (overlay == null) return;                            // 未接管：不弹（无副作用）
            if (_exclusiveTag != null) return;                      // 面板独占期间让位
            if (overlay.ClickPinned) return;
            if (template == null) { overlay.HidePreview(); return; }

            // 同 `RequestHoverCore`：模板路径（地区卡 / 牌库顶）也是单卡悬浮窗，同样允许指针保持
            overlay.KeepOpenWhilePointerInside = true;
            overlay.ShowFor(template, anchorRect, owner, side, null, instanceUid);
        }

        /// <summary>归属校验 + 兼容旧的"实例比对"（模板直连路径没有实例，`inst` 传 null 即可）。</summary>
        private static void EndHoverCore(object owner, CardInstance inst)
        {
            EndInspectionHover(owner);
            var overlay = ResolveOverlay(owner as Node);
            if (overlay == null) return;
            // ① 新语义：归属者引用比对
            if (owner != null && overlay.CurrentOwner != null && !ReferenceEquals(overlay.CurrentOwner, owner)) return;
            // ② 旧语义兜底：历史调用点（没有 owner）靠实例比对，避免"移开 A 却关掉 B"
            if (inst != null && overlay.Current != null && !ReferenceEquals(overlay.Current, inst)) return;
            // ③ 【2026-11-20·用户口径】指针已经在浮层上（或正穿过卡↔浮层之间那 12px 空隙）
            //    ⇒ 本次不关，改由浮层每帧盯指针（`TickPointerHold`）：离开浮层且没回原卡才收。
            //    注意顺序：归属校验必须在前 —— 快速切卡时"旧卡的离开"不能把新卡刚弹的浮层挂起。
            if (overlay.TryHoldOnPointerExit()) return;
            overlay.HidePreview();
        }
    }
}
