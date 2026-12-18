using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【共享·纯几何排版工具】卡牌在容器内的均匀平铺 / 定位 / 横置旋转 / ZIndex。
    /// 由单机 Arena（事件驱动）与联机 ArenaOl（快照驱动）共用，确保两套战场视觉完全一致，
    /// 且驱动方式（事件 vs 快照）彼此隔离、互不污染。
    ///
    /// 本类只做"几何排版"，不依赖任何 Manager / ZoneManager / 数据源，入参为容器 + 卡 UI。
    /// </summary>
    public static class CardLayoutHelper
    {
        // ============ 常量【唯一真源】 ============
        // 全工程玩家卡尺寸只认这里：Arena.Layout.cs / CardUI.cs / StackEntryUI / DeckZone /
        // GraveyardZone / OnlineDeckZone 一律引用本常量，禁止再写 100/140 字面量。
        // 【P0·2026-10-18】100×140 → 140×196（14:10 → 10:14 比例不变，整体放大 40%）。
        public const float CARD_WIDTH = 140;
        public const float CARD_HEIGHT = 196;
        public const float HAND_SPACING = 20;

        // 【2026-11-04·M5】**牌库 / 地区牌堆的缩略牌尺寸**（唯一真源）。
        // 它是全工程唯一"比战场卡小"的区域尺寸：面板本身只有 100×140，卡面按面板尺寸绘，
        // 所以换区时存在真实的尺寸差（100/140 = 0.714）。`CardZoneScaleAnim.DeckThumbScale`
        // 与 `DeckZone` / `OnlineDeckZone` 都必须引用这里，禁止各写一份 100/140。
        public const float DECK_CARD_WIDTH = 100f;
        public const float DECK_CARD_HEIGHT = 140f;

        // 【2026-11-06·B4】**世界牌堆（地区牌堆）的缩略卡背尺寸**（唯一真源）。
        // 地区卡真身是 196×140（`AreaCardUI`，1.4:1），而世界牌堆面板里画的是 140×100 的缩略卡背
        // —— 与真身同为 1.4:1，只是整体乘 0.714（＝`WorldDeckThumbScale`）。
        // 🔴 在此之前 `ArenaOl` 的世界牌堆锚点按 **196×140** 算，而实际卡背只有 140×100 ⇒
        //    锚点左上角恒定偏 (-28,-20)，"飞进/飞出地区牌堆"的落点与牌堆中心错位。
        public const float WORLD_DECK_CARD_WIDTH = 140f;
        public const float WORLD_DECK_CARD_HEIGHT = 100f;

        // 【2026-11-20·用户口径】**资产区的卡与牌库/墓地同尺寸**（100×140）。
        // 与牌库/墓地同源数值，但语义不同（那两处是"牌堆面板只有这么大"，资产区是"刻意要比战场卡小"），
        // 故各写一份名字、不合并成一个常量；数值真源仍然只有这一处。
        //
        // 实现方式＝**静止缩放**而不是改逻辑尺寸：卡仍按 140×196 建（卡内文字/角标的排版、命中、
        // 横置旋转、翻面曲线全都不动），只在资产区让 `CardUI.RestVisualScale = 0.714`。
        // 这样做的好处是"换区尺寸过渡"（`CardZoneScaleAnim`）**无需新机制**就能覆盖资产区：
        // 手牌→资产 = 从 1.0 缩到 0.714，资产→墓地 = 从 0.714 长回 1.0，与"牌库缩略牌→战场卡"
        // 走的是同一条 `CardPose.Scale → BeginZoneScale` 通道。
        public const float ASSET_CARD_WIDTH = 100f;
        public const float ASSET_CARD_HEIGHT = 140f;

        // 场上/手牌/资产卡 ZIndex 基准：高于争夺区背景槽位(AreaSlot)，避免被背景遮挡。
        // 【2026-10】层号统一收口到 Script.UI.Layers，此处保留别名仅供既有调用点使用。
        public const int ZINDEX_CARD_BASE = Layers.CardBase;

        /// <summary>
        /// 取某张卡 UI 的**逻辑尺寸**。玩家卡走本类常量（P0 起 140×196），
        /// 秘社卡（`CouncilCardUI`，独立卡种、非 CardUI 子类）仍是 100×140。
        /// 排版函数一律用它，禁止直接写 CARD_WIDTH/CARD_HEIGHT —— 否则秘社卡会被撑大。
        /// </summary>
        public static Vector2 SizeOf(Control card)
        {
            // 三类卡尺寸**不同源**，不能一刀切：
            //  · 玩家卡/秘社卡 → `CardLayoutHelper` / `CouncilCardUI`（竖卡）
            //  · 地区卡 → `AreaCardUI`（横向卡，1.4:1，与玩家卡完全不同的比例）
            if (card is CouncilCardUI) return new Vector2(CouncilCardUI.CARD_WIDTH, CouncilCardUI.CARD_HEIGHT);
            if (card is AreaCardUI) return new Vector2(AreaCardUI.CARD_WIDTH, AreaCardUI.CARD_HEIGHT);
            return new Vector2(CARD_WIDTH, CARD_HEIGHT);
        }

        /// <summary>
        /// 【2026-11-20】卡在当前区域的**视觉尺寸** ＝ 逻辑尺寸 × 静止缩放
        /// （资产区 0.714＝100/140，其余 1）。排版间距、居中、层叠露边一律用它，
        /// 否则资产卡会按 140 宽占位、实际只画 100 宽 ⇒ 每张露出的边比配置的 36px 更少、整排偏左。
        /// </summary>
        public static Vector2 VisualSizeOf(Control card)
        {
            Vector2 s = SizeOf(card);
            float k = RestScaleOf(card);
            return k >= 0.999f ? s : s * k;
        }

        private static float RestScaleOf(Control card)
            => card is CardUI player ? player.RestVisualScale : card is AreaCardUI area ? area.RestVisualScale : 1f;

        /// <summary>
        /// 【P4·2026-10-18】层叠平铺：资产区 / 分数区专用。每张只露 <paramref name="edge"/> 像素宽，
        /// 右卡压左卡（ZIndex 递增）；张数多到露边也放不下时**压缩露边**，绝不溢出容器。
        ///
        /// 为什么不再用 `LayoutCardsEvenly`：14 张资产按"并排 + 重叠"排会互相压到只剩一条缝且整体左偏，
        /// 玩家也读不出"有几张"；层叠让每张都能看见 36px 的边，数量一目了然（决策 4）。
        /// 悬停某张时由 `CardUI` 抬高其 ZIndex 即可看全卡面（不需要额外的浮层）。
        /// </summary>
        public static void LayoutStacked(Control container, System.Collections.Generic.List<Control> cards,
            float edge = 36f)
        {
            if (container == null || cards == null || cards.Count == 0) return;

            var valid = new System.Collections.Generic.List<Control>();
            foreach (var c in cards)
                if (c != null && GodotObject.IsInstanceValid(c)) valid.Add(c);
            if (valid.Count == 0) return;

            float containerWidth = container.Size.X;
            if (containerWidth <= 0) containerWidth = 400f;

            int n = valid.Count;
            // 【2026-11-20】按**视觉**尺寸排：资产卡缩放后只有 100 宽，露边仍是 36px 的"看得见的边"。
            float CardWidth(Control card)
            {
                Vector2 size = VisualSizeOf(card);
                return IsTapped(card) ? size.Y : size.X;
            }
            float cardW = CardWidth(valid[0]);

            if (n == 1)
            {
                PlaceCardInContainer(container, valid[0], (containerWidth - cardW) / 2f, 0);
                MarkStacked(valid[0]);
                return;
            }

            float widest = cardW;
            foreach (var card in valid) widest = Mathf.Max(widest, CardWidth(card));
            float usable = containerWidth - widest;
            float step = usable > 0f ? Mathf.Min(edge, usable / (n - 1f)) : 0f;
            if (step < 0f) step = 0f;

            float total = 0f;
            for (int i = 0; i < n; i++) total = Mathf.Max(total, step * i + CardWidth(valid[i]));
            float startX = Mathf.Max(0f, (containerWidth - total) / 2f);

            for (int i = 0; i < n; i++)
            {
                PlaceCardInContainer(container, valid[i], startX + i * step, i);
                MarkStacked(valid[i]);
            }
        }

        /// <summary>
        /// 【P4·决策 7·2026-10-18】**对手手牌紧凑**的几何别名 —— 现无调用点，保留语义。
        ///
        /// 与 `LayoutStacked` 的唯一差别是 `step = 0`：紧凑态要的就是"一张牌背"的外观，
        /// 张数由 `CardCountBadge` 的「×N」角标交代。
        ///
        /// **2026-10-19 已回退使用**：用户口径「对手手牌区域的折叠效果不好，对手手牌的折叠UI回退」——
        /// `ArenaOl.ArrangeChildren` 已恢复 `LayoutCardsEvenly`（逐张牌背平铺）。
        /// 本函数与 `LayoutPile` 仍被 `P5LayoutMathTests` 锁定几何（防止将来复用时改坏），
        /// 但**不要**在没有明确口径的情况下重新接回对手手牌。
        /// </summary>
        public static void LayoutCompactBacks(Control container, System.Collections.Generic.List<Control> cards)
            => LayoutPile(container, cards);

        /// <summary>
        /// 【2026-10-19】把一组卡**叠成一摞**（全部落在容器中央的同一位置，只露最上面一张）。
        ///
        /// 与 `LayoutCompactBacks` 是同一份实现（后者保留为"对手手牌"的语义别名）。
        /// **当前无调用点**：资产区曾用它（「折叠成一摞 + ×N」），2026-10-19 按用户口径
        /// 「资产区的折叠UI回退」改回 `LayoutStacked`（每张露 36px 边、能点到具体某张）。
        /// 保留本函数：`P5LayoutMathTests` 用它锁定"同一位置/居中"的几何契约，
        /// 将来做"真·牌堆"（如墓地/牌库的紧凑展示）时可直接复用。
        /// </summary>
        public static void LayoutPile(Control container, System.Collections.Generic.List<Control> cards)
        {
            if (container == null || cards == null || cards.Count == 0) return;

            var valid = new System.Collections.Generic.List<Control>();
            foreach (var c in cards)
                if (c != null && GodotObject.IsInstanceValid(c)) valid.Add(c);
            if (valid.Count == 0) return;

            float containerWidth = container.Size.X;
            if (containerWidth <= 0) containerWidth = 400f;

            Vector2 cardSize = SizeOf(valid[0]);
            float startX = Mathf.Max(0f, (containerWidth - cardSize.X) / 2f);

            for (int i = 0; i < valid.Count; i++)
                PlaceCardInContainer(container, valid[i], startX, i);
        }

        /// <summary>
        /// 【2026-10-19】牌堆缩略的**错位步长**：保证 `(count-1) * step ≤ maxTotal`。
        ///
        /// 牌库/世界牌库用"每张向右下挪一点点"来表现"这是一叠牌"。步长写死时张数一多，
        /// 整叠会斜出面板（联机牌库 2px/张 × 约 40 张 = 80px，远超 100×140 的面板）。
        /// 这里统一封顶：**张数越多步长越小**，张数少时仍保留可辨识的错位。
        /// </summary>
        public static float PileStep(int count, float step, float maxTotal)
        {
            if (count <= 1) return 0f;
            float capped = Mathf.Min(step, maxTotal / (count - 1f));
            return capped < 0f ? 0f : capped;
        }

        private static void MarkStacked(Control card)
        {
            if (card is CardUI cui) cui.StackedMode = true;
        }

        /// <summary>
        /// 【共享·真实视觉包围盒】把控件的四个角经 `GetGlobalTransform()` 变换后取 AABB。
        ///
        /// 为什么需要它：`Control.GetGlobalRect()` 返回的是 `Rect2(transform.origin, size)`——
        /// 旋转后 **size 不跟着转**，于是 90° 横置卡（以及它身上的角标胶囊）会拿到一个
        /// "从视觉左上角向右下铺开"的矩形，与画面里的区域错开。悬停命中、面板锚点若直接用它，
        /// 就会出现"胶囊明明在这里、悬停却没反应 / 面板偏出去一截"。
        ///
        /// 卡面本身的 `GetVisualGlobalRect()` 一直是这套算法（横置选目标/悬浮预览都靠它），
        /// 这里提成公共实现，供角标胶囊、宿主范围判定、展开面板锚点共用，避免三处各写一份再漂移。
        /// 未入树 / 已释放时返回零矩形（调用方自行判空）。
        /// </summary>
        public static Rect2 VisualGlobalRect(Control control)
        {
            if (control == null || !GodotObject.IsInstanceValid(control)) return new Rect2();

            Transform2D gt = control.GetGlobalTransform();
            Vector2 size = control.Size;
            Vector2 p1 = gt * new Vector2(0f, 0f);
            Vector2 p2 = gt * new Vector2(size.X, 0f);
            Vector2 p3 = gt * new Vector2(0f, size.Y);
            Vector2 p4 = gt * new Vector2(size.X, size.Y);

            float minX = Mathf.Min(Mathf.Min(p1.X, p2.X), Mathf.Min(p3.X, p4.X));
            float minY = Mathf.Min(Mathf.Min(p1.Y, p2.Y), Mathf.Min(p3.Y, p4.Y));
            float maxX = Mathf.Max(Mathf.Max(p1.X, p2.X), Mathf.Max(p3.X, p4.X));
            float maxY = Mathf.Max(Mathf.Max(p1.Y, p2.Y), Mathf.Max(p3.Y, p4.Y));
            return new Rect2(new Vector2(minX, minY), new Vector2(maxX - minX, maxY - minY));
        }

        /// <summary>
        /// 读取卡的横置状态（兼容 CardUI 与 CouncilCardUI）。
        /// </summary>
        public static bool IsTapped(Control card)
            => card is CardUI cui ? cui.IsTapped
             : card is CouncilCardUI cci ? cci.IsTapped
             : false;

        /// <summary>
        /// 【转变·2026-11-09 用户口径】该卡是否**倒置显示**（转变后的那一面）。
        /// 与 <see cref="IsTapped"/> 对称：两种卡各读自己的标记，排版只消费结果。
        /// </summary>
        public static bool IsInverted(Control card)
            => card is CardUI cui2 ? cui2.IsInverted
             : card is CouncilCardUI cci2 ? cci2.IsInverted
             : false;

        /// <summary>
        /// 在容器内均匀平铺一组卡（放得下居中，放不下压缩间距允许重叠，右卡压左卡）。
        /// 横置卡视觉宽=原高(CARD_HEIGHT)，竖置=原宽(CARD_WIDTH)，保证视觉一致。
        /// </summary>
        public static void LayoutCardsEvenly(Control container, System.Collections.Generic.List<Control> cards)
        {
            if (container == null || cards == null || cards.Count == 0) return;

            float containerWidth = container.Size.X;
            if (containerWidth <= 0) containerWidth = 1152;

            // 每张卡的视觉宽度（横置旋转后宽=卡高，竖置=卡宽；按卡种取尺寸，并乘上该区域的静止缩放）
            System.Span<float> visW = cards.Count <= 128 ? stackalloc float[cards.Count] : new float[cards.Count];
            for (int i = 0; i < cards.Count; i++)
            {
                var s = VisualSizeOf(cards[i]);
                visW[i] = IsTapped(cards[i]) ? s.Y : s.X;
            }

            int n = cards.Count;
            if (n == 1)
            {
                PlaceCardInContainer(container, cards[0], (containerWidth - visW[0]) / 2f, 0);
                return;
            }

            float sumVisW = 0;
            foreach (var w in visW) sumVisW += w;
            float idealTotal = sumVisW + HAND_SPACING * (n - 1);

            float startX;
            float gap = HAND_SPACING;
            if (idealTotal <= containerWidth)
            {
                startX = (containerWidth - idealTotal) / 2f;   // 放得下：整体居中
            }
            else
            {
                // 放不下：压缩间距使总视觉宽恰好等于容器宽，绝不超出容器（允许重叠）
                startX = 0f;
                gap = (containerWidth - sumVisW) / (n - 1f);
            }

            float x = startX;
            for (int i = 0; i < n; i++)
            {
                // 每张卡视觉左缘 = x；横置卡视觉中心对齐到其视觉宽度中点
                PlaceCardInContainer(container, cards[i], x, i);
                x += visW[i] + gap;
            }
        }

        /// <summary>
        /// 【争夺区统一平铺·唯一真相源】单机 Arena 与联机 ArenaOl **必须**走这里，杜绝两侧序列口径漂移。
        ///
        /// 序列 = 争夺区角色卡（**全集，不做任何 IsAttached/IsSeal 过滤**）+ 地区附属/封印（AttachedTo/SealedBy 为 null）。
        /// 【2026-10 修复】联机曾用"遍历容器子节点 + !IsAttached && !IsSeal"取角色，会把
        /// 「形态角色」这类卡（EffectEngine.SyncFormZone → ZoneManager.MoveFormZone 迁入争夺区后
        /// **显式保持 IsAttached=true**，如 JC027"它仍然是附属"）从序列中剔除 ⇒ 该卡停留旧位、
        /// 且其它卡 index/视觉宽总和变化而整体位移（表现为横置卡错位、两张 JC027 完全重叠）。
        /// 单机口径为"争夺区 UI 全集"，此处以单机为准。
        /// </summary>
        /// <param name="container">争夺区容器（AreaSlot 的 Player1Area / Player2Area）。</param>
        /// <param name="areaZoneCards">争夺区桶内的卡 UI 全集（含形态角色）。</param>
        /// <param name="areaAttachSeals">结附/封印于该地区（无宿主卡）的附属与封印。</param>
        /// <param name="orderMergedRow">合并后按快照中的暗藏者顺序重排同组槽位。</param>
        public static void LayoutAreaRow(Control container,
            System.Collections.Generic.List<Control> areaZoneCards,
            System.Collections.Generic.List<Control> areaAttachSeals,
            System.Action<System.Collections.Generic.List<Control>> orderMergedRow = null)
        {
            if (container == null) return;

            var all = new System.Collections.Generic.List<Control>();
            if (areaZoneCards != null)
                foreach (var c in areaZoneCards)
                    if (c != null && GodotObject.IsInstanceValid(c)) all.Add(c);
            if (areaAttachSeals != null)
                foreach (var c in areaAttachSeals)
                    if (c != null && GodotObject.IsInstanceValid(c)) all.Add(c);

            // 跨区洗混只改展示槽位，不改牌的规则区位或相对宿主。
            if (areaAttachSeals != null) orderMergedRow?.Invoke(all);
            LayoutCardsEvenly(container, all);
        }

        /// <summary>
        /// 单张卡放入容器：设置锚点/尺寸/枢轴/横置旋转/位置/ZIndex。
        /// 横置模型：逻辑 Size 不变，整体旋转 90°（视觉 (卡高, 卡宽)）。
        /// </summary>
        public static void PlaceCardInContainer(Control container, Control card, float visualX, int z)
        {
            Vector2 cardSize = SizeOf(card);
            float cardW = cardSize.X, cardH = cardSize.Y;
            bool isTapped = IsTapped(card);
            // 【2026-11-20】视觉尺寸＝逻辑尺寸 × 静止缩放（资产区 0.714）：位置按"看得见的那个框"算，
            // 逻辑 Size/Pivot 仍是 140×196（缩放绕枢轴中心进行 ⇒ 视觉中心 = Position + Pivot）。
            Vector2 visual = VisualSizeOf(card);
            float visW = isTapped ? visual.Y : visual.X;
            float visH = isTapped ? visual.X : visual.Y;

            // 视觉框中心（相对于容器）
            float visCenterX = visualX + visW / 2f;
            float visCenterY = container.Size.Y > visH
                ? container.Size.Y / 2f
                : visH / 2f;

            // 逻辑尺寸＝卡种尺寸，PivotOffset = 尺寸/2。
            // 【2026-09 修复】逻辑左上角 = 视觉中心 - PivotOffset（**不旋转**）：Godot 的旋转绕 PivotOffset 进行，
            // 旋转后视觉中心仍在 `Position + PivotOffset`（实测：Position=(0,0)/pivot=(50,70)/90° → 视觉中心 (50,70)，
            // 而 `pivot.Rotated(90°)` = (-70,50) ⇒ 原写法让**横置卡**整体偏移 (120,20)）。
            Vector2 pivot = cardSize / 2f;
            Vector2 localPos = new Vector2(visCenterX, visCenterY) - pivot;

            card.AnchorLeft = 0; card.AnchorRight = 0;
            card.AnchorTop = 0; card.AnchorBottom = 0;
            // 【2026-11-20】不能一刀切写 `Scale = One`：`CardUI` 的 `Scale` 由 `ApplyVisualScale()` 独占，
            // 资产区的静止缩放（0.714）就住在那里；直写 One 会把小卡瞬间撑回全尺寸（下一帧才自愈）。
            if (card is CardUI rc) rc.ResetVisualScale();
            else if (card is AreaCardUI area) area.ResetVisualScale();
            else card.Scale = Vector2.One;
            // 【P3a】折叠成角标的卡重新摆到场上时必须恢复可见（联机同一套规则）
            card.Visible = true;
            // 【P4】默认非层叠；LayoutStacked 会在放置后再置回 true
            if (card is CardUI cuiStack) cuiStack.StackedMode = false;
            // 先调最小尺寸，再调 Size，防止被旧的最小尺寸限制
            card.CustomMinimumSize = cardSize;
            card.Size = cardSize;
            card.PivotOffset = pivot;
            // 【2026-11-06·S1】横置/重置的旋转过渡，三步走（顺序不能换）：
            //  ① 先写**目标角** —— 下面 `SetSmoothTarget` 读实时 `GlobalPosition`，它含 `pivot − R·pivot` 项，
            //     必须已是目标姿态才能算对（否则就是注释里那个"横置卡整体偏移"）；
            //  ② `SetSmoothTarget` 取目标位；
            //  ③ `BeginTappedRotation` 把角度退回起点，交给 `CardUI._Process` 插值过去。
            // 只对 `CardUI` 生效；秘社卡等其它 Control 保持瞬置（它们的旋转不参与本排版口径）。
            bool tapRotation = card is CardUI tapUi && tapUi.PrepareTappedRotation(isTapped);
            // 【转变·2026-11-09】非 `CardUI`（秘社卡等）走瞬置兜底；倒置＝再叠 180°（横置合计 270°）。
            bool invertedPose = IsInverted(card);
            if (!(card is CardUI)) card.RotationDegrees = isTapped ? 90f + (invertedPose ? 180f : 0f)
                                                                   : (invertedPose ? 180f : 0f);
            card.Position = localPos;
            // 【2026-11-08·7-1b】记下"排版静止位"：快照收尾的 `SyncSmoothTargets` 只能靠它重算目标，
            // 不能读 `GlobalPosition`（飞行途中那是半路位置，见 `CardUI.RestCenterLocal` 的注释）。
            // 🔴 存的是**视觉中心**（含枢轴项 ⇒ 与旋转角无关），不是 `Position`：见 `RestGlobalOrigin`。
            if (card is CardUI restUi)
            {
                restUi.RestCenterLocal = new Vector2(visCenterX, visCenterY);
                restUi.RestRotationDeg = restUi.TargetRotationDeg;
                restUi.RestOwner = container;
            }
            // TargetPosition 为平滑移动动画专用属性；玩家卡与秘社卡都实现了该属性，统一设置。
            // 【2026-10 修复·横置卡偏移根因】平滑目标必须取"设置完 Size/Pivot/Rotation/Position 之后"的实时 GlobalPosition，
            // 不能再用 `container.GlobalPosition + localPos`：
            //   旋转 Control 的 transform origin = Position + pivot − R·pivot（scale=1），
            //   90° 时 pivot − R·pivot = (50,70) − (−70,50) = (120,20)
            //   ⇒ 横置卡 GlobalPosition = Position + (120,20)。旧算式少了该枢轴项，
            //   CardUI._Process 每帧 GlobalPosition.Lerp(_targetPosition) 会把横置卡稳定拉到
            //   `localPos − (120,20)` —— 这正是反复修不掉的"横置卡整体偏移"；
            //   而结附于它的附属用的是自锁写法 `TargetPosition = GlobalPosition`（不漂移）
            //   ⇒ 宿主漂移、附属不动 ⇒ 表现为"横置角色与它的附属性分离"。
            // 与 Arena.Layout 附属/封印定位（ui.TargetPosition = ui.GlobalPosition）完全同口径。
            if (card is CouncilCardUI council)
                council.SetLayoutCenter(container, new Vector2(visCenterX, visCenterY));
            SetSmoothTarget(card, container, localPos);
            // ③ 目标位已取好 ⇒ 现在可以退回起点角，让 `_Process` 边转边滑。
            // **必须排在 `CardMoveAnim.Apply` 之前**：它读的是此刻（目标姿态）的 `GlobalPosition`。
            if (tapRotation) ((CardUI)card).BeginTappedRotation();
            // 场上/手牌/资产卡统一抬高 ZIndex 基准，确保不被争夺区背景(AreaSlot, ZIndex 0~6)遮挡
            if (card is CardUI hand && hand.IsHandContext) hand.SetHandOrder(ZINDEX_CARD_BASE + z);
            else card.ZIndex = ZINDEX_CARD_BASE + z;   // 索引越大越靠右越在上层，实现右卡压左卡

            // 【2026-10-21】换区平滑移动的收尾：若调用方在**摘出旧父节点之前**已 `CardMoveAnim.Capture`，
            // 就把卡片回跳到旧屏幕位置并抬层 —— 上面的 `SetSmoothTarget` 已把 `TargetPosition` 写成
            // "排版后的静止位"（自锁值），正好当动画终点用（详见 `CardMoveAnim` 类注释）。
            CardMoveAnim.Apply(card);
        }

        /// <summary>
        /// 设置卡的"平滑归位目标"（CardUI / CouncilCardUI 的 _Process 用 GlobalPosition.Lerp 逼近它）。
        /// 【2026-10】必须传刚排好版的 card，内部读其 **实时 GlobalPosition**（自动含旋转枢轴项），
        /// 从而保证横置/竖置两侧一致、不与自锁的附属/封印目标口径冲突。
        /// 尚未入树（无父节点）时 GlobalPosition 会退化为本地坐标，兜底回旧算式。
        /// </summary>
        public static void SetSmoothTarget(Control card, Control container, Vector2 localPosFallback)
        {
            if (card == null) return;
            Vector2 target = (card.GetParent() != null)
                ? card.GlobalPosition
                : (container != null ? container.GlobalPosition + localPosFallback : localPosFallback);
            if (card is CardUI cui) cui.TargetPosition = target;
            else if (card is CouncilCardUI cci) cci.TargetPosition = target;
        }

        /// <summary>
        /// 【旋转卡「静止位 → 全局 origin」的**唯一公式**】2026-11-10。
        ///
        /// Godot 里 `Control.GlobalPosition` 是 transform **origin**，不是视觉中心：
        ///     视觉中心 = Position + PivotOffset（旋转和缩放均围绕 pivot）
        ///     origin   = Position + pivot − R·(静止缩放 × pivot)
        /// ⇒ 已知视觉中心反推 origin：`originLocal = centerLocal − R·(静止缩放 × pivot)`。
        ///
        /// 为什么必须收敛成一处：这个 `pivot − R·pivot` 项在本工程里被手算过至少三次
        /// （`PlaceCardInContainer` 的平滑目标、`BeginTappedRotation` 的中心回算、`SyncSmoothTargets`
        /// 的静止位重算），每次漏一个就表现为用户反复报的「横置卡整体偏移」，
        /// 而且**竖置卡永远不偏**（0° 时该项为 0）⇒ 很容易被误判成"横置逻辑的问题"。
        /// 以后凡是按"排版静止位"重算屏幕坐标，一律调本方法，禁止再写 `父变换 * Position`。
        /// </summary>
        /// <param name="card">卡控件（读取枢轴及静止缩放，不读取当前动画缩放）。</param>
        /// <param name="owner">排版时的父容器。</param>
        /// <param name="centerLocal">排版静止位的**视觉中心**（容器局部）。</param>
        /// <param name="rotationDeg">排版**目标角**（不是动画中间角）。</param>
        public static Vector2 RestGlobalOrigin(Control card, Control owner, Vector2 centerLocal, float rotationDeg)
        {
            if (card == null || owner == null) return centerLocal;
            Vector2 pivot = card.PivotOffset * RestScaleOf(card);
            Vector2 originLocal = centerLocal - pivot.Rotated(Mathf.DegToRad(rotationDeg));
            return owner.GetGlobalTransform() * originLocal;
        }
    }
}
