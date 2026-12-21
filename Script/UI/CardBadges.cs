using System.Collections.Generic;
using Godot;
using Script.Game.Entities;

namespace Script.UI
{
    /// <summary>角标种类：封印 / 附属（**两个不同区域，绝不混在一起展示**）。</summary>
    public enum CardBadgeKind
    {
        Seal = 0,     // 封印区×N —— 被封印在本卡上
        Attach = 1,   // 附属区×N —— 结附在本卡上
    }

    /// <summary>
    /// 宿主卡（角色 / 秘社）身上的两类「区域关系」标记 + 「指示物数量」标记。
    ///
    /// 【2026-10-29 用户口径·角标分层】三件事分三个位置，互不挤占：
    ///  ① **封印区×N / 附属区×N**：移到**卡片中间**，横排、向左对齐，做成**胶囊**（深底 + 彩色细边框 + 圆角）
    ///     —— 视觉语言与 `CardRoleMarker`（地区内「附属 / 封印」左下角身份标）同款，但配色刻意区分：
    ///     地区内是青绿/淡紫，这里是暖橙（封印区）/天蓝（附属区）。
    ///     文案由旧的 `封×N` / `附×N` 改为 `封印区×N` / `附属区×N`（玩家读不出"封/附"指哪个区域）。
    ///  ② **指示物数量**（`时间标志×1` / `锁定标志×1`）：留在**右下角**（原来封/附所在的位置），
    ///     暖金文字 + 黑描边，一物一行，整列自下而上生长，纯显示不接 hover。
    ///  ③ 两块的**层级**都是宿主卡的子节点 + `ZAsRelative` + `ZIndex=1` ⇒ 压在自己的卡面之上，
    ///     又跟随宿主卡与其它卡的相对层序（宿主被别的卡压住时角标也一起被压住）。
    ///
    /// 秘社卡（`CouncilCardUI`，100×140）走同一份实现：胶囊在放不下时**自动折行**（仍左对齐）。
    ///
    /// 为什么封印与附属必须分开：两者来自**两个不同区域**，混在一个列表里玩家会选错对象；
    /// 故两个胶囊各自是**独立 hover 命中区**（`CardBadgeKind`），悬浮哪个只展开哪一类。
    ///
    /// 【2026-10-29 修复·hover 丢失】**命中判定改为每帧几何轮询**（`TickHover`），不再依赖
    /// 胶囊自己的 `mouse_entered/mouse_exited`：
    ///  · 胶囊是**排版产物**——`ApplyFor` / `RefreshHostBadge` 会在快照重建、成员增减时新建或重排，
    ///    而 Godot 的 `mouse_entered` 只在"鼠标移动"的那一刻判定一次；鼠标本来就停在卡面上不动时
    ///    （例如刚把一张卡结附上去，角标在鼠标底下凭空长出来）**不会补发 enter 事件** ⇒ 表现为
    ///    "角标在、但悬停毫无反应"（用户实测：封/附的 hover 展开彻底失效）。
    ///  · 胶囊又夹在 `__CardRelations`（FullRect 中间层）里，命中还额外受兄弟节点/裁剪/层级影响，
    ///    事件驱动的脆弱点太多。
    ///  · 轮询与项目既有红线一致：「容器级 hover 一律矩形轮询（`CardLayoutHelper.VisualGlobalRect().HasPoint`），
    ///    不用 `mouse_entered/exited`」。收起一侧本来就是轮询（`ArenaOl.TickBadgePeek`），
    ///    现在展开/收起同源，不会再出现"展开靠事件、收起靠轮询"的半截状态。
    ///  · 【2026-11-01 修复·横置卡角标错位】**命中矩形必须取视觉 AABB**：
    ///    胶囊是宿主卡的子节点，宿主横置（旋转 90°）时胶囊也跟着转；`Control.GetGlobalRect()`
    ///    不会旋转尺寸（仍是"原点向右下铺开的未旋转矩形"），于是画在那里的胶囊与"能悬停到的矩形"
    ///    错开——用户实测"横置卡上的封印区/附属区悬浮区与显示不一致、有偏移"。
    ///    改用 `CardLayoutHelper.VisualGlobalRect`（四角经 `GetGlobalTransform` 变换后取 AABB）后，
    ///    画在哪就命中哪；宿主粘滞范围同样按视觉框算。
    /// 副作用（正面）：胶囊因此可以是纯视觉（`MouseFilter=Ignore`），永远不会吞掉卡的点击/拖拽。
    ///
    /// Web 安全红线遵守：不使用 ToLower*/无参 StartsWith/EndsWith/Sort/OrdinalIgnoreCase/Char.IsDigit 等。
    /// </summary>
    public static class CardBadges
    {
        private const string CounterRootName = "__CardCounters";
        private const string AllocationName = "__TimeAllocation";

        /// <summary>复用场上和选卡窗的 BattleCardPlate 文本遮罩、指示物视窗，不改实例上的标志。</summary>
        public static void ShowTimeAllocation(Control host, int selected, int available, bool grid = false)
        {
            if (!GodotObject.IsInstanceValid(host)) return;
            if (host is CardUI { VisualFaceUp: false } or CouncilCardUI { IsFaceUp: false })
            {
                ClearTimeAllocation(host);
                return;
            }
            // 选卡窗有时只收到区域引用，缺失的时间标志按请求上限补画。
            if (grid && host is CardUI { Instance: { } inst } && available > 0 &&
                !inst.Counters.ContainsKey("时间标志") && !inst.Counters.ContainsKey("时间标记"))
            {
                var display = new Dictionary<string, int>(inst.Counters) { ["时间标志"] = available };
                BattleCounters.Apply(host, display);
            }
            host.GetNodeOrNull<BattleCounters>(CounterRootName)?.FocusTime();
            var label = host.GetNodeOrNull<Label>(AllocationName);
            if (label == null)
            {
                label = new Label
                {
                    Name = AllocationName, ZIndex = 6,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                host.AddChild(label);
                label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
                // 网格中的附属/封印角标占据卡面中心，分配进度置于其上方。
                if (grid && host.HasNode(RelationRootName))
                    label.AnchorTop = label.AnchorBottom = .28f;
                label.GrowHorizontal = Control.GrowDirection.Both;
                label.GrowVertical = Control.GrowDirection.Both;
                CardBadgeStyle.Apply(label, 15, CardBadgeStyle.ValueOutline);
            }
            label.Text = $"已选 {selected}/{available}";
        }

        public static void ClearTimeAllocation(Control host)
        {
            if (!GodotObject.IsInstanceValid(host) || !host.HasNode(AllocationName)) return;
            RemoveNode(host, AllocationName);
            host.GetNodeOrNull<BattleCounters>(CounterRootName)?.ReleaseTime();
            if (host is CardUI { Instance: { } inst, KeepPrintedFace: false })
                BattleCounters.Apply(host, inst.Counters);
        }
        private const string RelationRootName = "__CardRelations";

        // ---- 指示物（右下角）----
        private const int CounterFontSize = 12;
        private const float CounterRightPad = 4f;   // 让开卡框描边（2px 会压在金色边框上）
        private const float CounterMinBoxW = 40f;
        private const float CounterRowH = 18f;

        // ---- 封印区/附属区（中段横排胶囊）----
        private const int RelationFontSize = 10;
        private const float RelationPillH = 16f;
        private const float RelationGapX = 4f;
        private const float RelationGapY = 3f;
        private const float RelationMargin = 4f;     // 距卡左/右边缘 / 极端情况下的最小上下留白
        private const float RelationPadX = 6f;       // 胶囊左右内边距

        private const float FallbackCardW = 140f;    // CardLayoutHelper.CARD_WIDTH
        private const float FallbackCardH = 196f;    // CardLayoutHelper.CARD_HEIGHT

        /// <summary>粘滞容差：卡面 hover 抬升/放大时胶囊会移开，指针仍算"在宿主卡上"的额外余量。</summary>
        private const float HoverStickyGrow = 8f;

        private const string SealName = "Seal";
        private const string AttachName = "Attach";
        private const string CounterNamePrefix = "Counter";
        private const string PillLabelName = "Text";

        /// <summary>封印区胶囊色（暖橙）——刻意区别于 `CardRoleMarker.SealColor`（淡紫）与指示物的暖金。</summary>
        public static readonly Color SealZoneColor = new Color(1f, 0.62f, 0.32f, 1f);

        /// <summary>附属区胶囊色（天蓝）——刻意区别于 `CardRoleMarker.AttachColor`（青绿）。</summary>
        public static readonly Color AttachZoneColor = new Color(0.55f, 0.82f, 1f, 1f);

        /// <summary>胶囊底色（深，半透明 ⇒ 压在任意卡图上都能读）。</summary>
        public static readonly Color PillBg = new Color(0.05f, 0.06f, 0.08f, 0.78f);

        /// <summary>悬浮某个角标（宿主卡 UI + 角标种类）。由战场视图注入（`ArenaOl`）。
        /// **只在"悬停目标发生变化"时派发一次**（不是每帧），视图可直接在里面开关面板。</summary>
        public static System.Action<Control, CardBadgeKind> OnBadgeHover;

        /// <summary>离开某个角标。视图通常延迟一小会儿再收起，避免鼠标在角标↔展开面板之间移动时闪断。</summary>
        public static System.Action<Control, CardBadgeKind> OnBadgeHoverEnd;

        // ---- hover 轮询状态（几何判定，见类注释「2026-10-29 修复·hover 丢失」）----
        private sealed class HoverTarget
        {
            public Control Pill;
            public Control Host;
            public CardBadgeKind Kind;
        }

        /// <summary>全部已建出的胶囊。用弱校验（`GodotObject.IsInstanceValid`）在轮询中自动剔除已释放项。</summary>
        private static readonly List<HoverTarget> HoverTargets = new();

        private static bool _hasHover;
        private static Control _hoverHost;
        private static CardBadgeKind _hoverKind;

        /// <summary>
        /// 把卡上的指示物（`CardInstance.Counters`）转成角标文本，如 `"时间标志×2"`、`"锁定标志×1"`。
        /// 顺序＝字典枚举顺序（计数器的登记先后），数量 ≤ 0 的条目不显示。
        /// <para>抽成公共方法的原因：文案必须与视图端的其它文字口径一致，且单测直接断言这里。</para>
        /// </summary>
        public static List<string> BuildCounterTexts(CardInstance inst)
        {
            var list = new List<string>();
            if (inst?.Counters == null) return list;
            foreach (var kv in inst.Counters)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value <= 0) continue;
                list.Add($"{kv.Key}×{kv.Value}");
            }
            return list;
        }

        /// <summary>
        /// 按实例的**区域关系**重算全部角标（唯一入口）：封印/附属数量直接从实例链接数出来，
        /// 与悬浮展开面板的过滤条件同源（`SealedBy == 本宿主` / `AttachedTo == 本宿主`）。
        /// 幂等：同一实例重复调用只更新文本/位置，不累积节点。
        /// </summary>
        /// <param name="registerHover">是否把胶囊登记进悬停轮询表。
        /// 展开面板里的**镜像卡**传 false：它们只需要"显示得和场上一致"（指示物/区域数），
        /// 不应该在面板内部再触发一层角标展开（否则悬停面板的卡会重建出另一个面板）。</param>
        public static void ApplyFor(Control host, CardInstance inst, bool registerHover = true)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return;
            if (inst == null) { Clear(host); return; }

            int attached = 0;
            if (inst.AttachedCards != null)
                foreach (var m in inst.AttachedCards)
                    if (m != null && ReferenceEquals(m.AttachedTo, inst)) attached++;

            int sealedCount = 0;
            if (inst.SealedCards != null)
                foreach (var s in inst.SealedCards)
                    if (s != null && ReferenceEquals(s.SealedBy, inst)) sealedCount++;

            if (host is CardUI { KeepPrintedFace: false } or CouncilCardUI)
            {
                BattleCounters.Apply(host, inst.Counters);
                ApplyRelations(host, attached, sealedCount, registerHover);
                return;
            }
            Apply(host, attached, sealedCount, BuildCounterTexts(inst), registerHover);
        }

        /// <summary>
        /// 更新宿主卡角标（两块独立重算：中段「封印区/附属区」胶囊 + 右下角指示物数量）。
        /// 两块各自全部为空时只移除**自己那一块**（例如封印被清空不该连带把指示物也抹掉）。
        /// </summary>
        /// <param name="counterTexts">指示物角标文本（可空/可空列表）。按数组顺序从上往下排。</param>
        /// <param name="registerHover">是否登记悬停命中（见 `ApplyFor` 同名参数）。</param>
        public static void Apply(Control host, int attached, int sealedCount,
            IReadOnlyList<string> counterTexts = null, bool registerHover = true)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return;
            if (host is CardUI { KeepPrintedFace: false } or CouncilCardUI)
            {
                // 兼容手工传入的旧版角标列表，常规场上卡直接走 ApplyFor 的实例数据。
                var counters = new Dictionary<string, int>();
                if (counterTexts != null)
                    foreach (var text in counterTexts)
                    {
                        if (string.IsNullOrEmpty(text)) continue;
                        int split = text.LastIndexOf('×');
                        if (split > 0 && int.TryParse(text.Substring(split + 1), out int n))
                            counters[text.Substring(0, split)] = n;
                        else counters[text] = 1;
                    }
                BattleCounters.Apply(host, counters);
            }
            else ApplyCounters(host, counterTexts);
            ApplyRelations(host, attached, sealedCount, registerHover);
        }

        /// <summary>移除两类角标（离开场上 / 数量归零时的清理）。</summary>
        public static void Clear(Control host)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return;
            if (host is CardUI { KeepPrintedFace: false } or CouncilCardUI)
                BattleCounters.Apply(host, null);
            else RemoveNode(host, CounterRootName);
            RemoveNode(host, RelationRootName);
        }

        // ============================================================
        // hover：每帧几何轮询（唯一入口，见类注释「2026-10-29 修复·hover 丢失」）
        // ============================================================

        /// <summary>
        /// 视图每帧调用一次（传当前鼠标全局坐标）。命中某个胶囊时派发 <see cref="OnBadgeHover"/>，
        /// 离开时派发 <see cref="OnBadgeHoverEnd"/>；同一目标持续悬停**只派发一次**（面板不会被反复重建）。
        ///
        /// 【2026-10-29 修复·抬升即失焦】**粘滞保持**：命中不到胶囊、但鼠标仍落在**当前宿主卡**上时
        /// 不派发结束。原因：卡面 hover 会抬升 28px 并放大 1.18x（`CardHoverPolicy`），胶囊跟着上移/变大，
        /// 指针瞬间脱离胶囊矩形 ⇒ 按"严格矩形"判定会出现「指针一到胶囊上，卡一抬、胶囊跑掉、展开又被收回」
        /// 的抖动（真机实测：胶囊位置在 (334,927,53,16) 与 (334.72,897.56,62.5,18.9) 之间来回跳）。
        /// 保持展开直到指针离开宿主卡，与收起判定（`TickBadgePeek` 同样把宿主卡算在范围内）同口径。
        /// </summary>
        public static void TickHover(Vector2 globalMouse)
        {
            if (TryPickHover(globalMouse, out Control host, out CardBadgeKind kind))
            {
                if (_hasHover && ReferenceEquals(_hoverHost, host) && _hoverKind == kind) return;
                _hasHover = true;
                _hoverHost = host;
                _hoverKind = kind;
                OnBadgeHover?.Invoke(host, kind);
                return;
            }
            if (_hasHover && IsMouseOnHoverHostCard(globalMouse)) return;   // 粘滞，见方法注释
            EndHover();
        }

        /// <summary>鼠标是否仍在"当前展开的宿主卡"上（胶囊的父卡；容差 8px 覆盖抬升/放大过程中的中间态）。</summary>
        private static bool IsMouseOnHoverHostCard(Vector2 globalMouse)
        {
            Control host = _hoverHost;
            if (host == null || !GodotObject.IsInstanceValid(host) || !host.Visible) return false;
            if (host.IsInsideTree() && !host.IsVisibleInTree()) return false;
            return CardLayoutHelper.VisualGlobalRect(host).Grow(HoverStickyGrow).HasPoint(globalMouse);
        }

        /// <summary>显式结束悬停（鼠标离开战场 / 视图切走时调用）。幂等。</summary>
        public static void EndHover()
        {
            if (!_hasHover) return;
            Control prevHost = _hoverHost;
            CardBadgeKind prevKind = _hoverKind;
            _hasHover = false;
            _hoverHost = null;
            if (prevHost != null && GodotObject.IsInstanceValid(prevHost))
                OnBadgeHoverEnd?.Invoke(prevHost, prevKind);
        }

        /// <summary>
        /// 只清 hover 记账（**不动**胶囊登记表）：视图切视角/拆场时用。
        /// 不清记账的话，下一次悬停可能因为"上一次的 host 还没变"被 `TickHover` 的幂等短路吃掉一次展开。
        /// 不能顺手清登记表：登记表是**进程级静态**的，切视角后胶囊还在（重建也会重新登记），
        /// 清了就会出现"胶囊画在屏幕上、却永远命中不到"（2026-10-29 用户实测的悬停失效）。
        /// </summary>
        public static void ForgetHover()
        {
            _hasHover = false;
            _hoverHost = null;
        }

        /// <summary>清空 hover 记账 **并**清空胶囊登记表（整场销毁/单测收尾用）。</summary>
        public static void ResetHover()
        {
            ForgetHover();
            HoverTargets.Clear();
        }

        // 完整退场时清掉静态登记对宿主及其事件接收方的引用。切视角仍只走 ForgetHover。
        internal static void ReleaseTree(Node root)
        {
            for (int i = HoverTargets.Count - 1; i >= 0; --i)
            {
                var target = HoverTargets[i];
                if (!GodotObject.IsInstanceValid(target?.Host) || !GodotObject.IsInstanceValid(target.Pill) ||
                    root == target.Host || root.IsAncestorOf(target.Host) || root.IsAncestorOf(target.Pill))
                    HoverTargets.RemoveAt(i);
            }
            if (!GodotObject.IsInstanceValid(_hoverHost) || root == _hoverHost || root.IsAncestorOf(_hoverHost))
                ForgetHover();
        }

        /// <summary>
        /// 命中测试：鼠标落在哪个胶囊上（后建者优先，覆盖多层卡叠放的情形）。
        /// 已释放/不可见的胶囊会被跳过并从登记表剔除，避免节点泄漏后仍被判定命中。
        /// </summary>
        public static bool TryPickHover(Vector2 globalMouse, out Control host, out CardBadgeKind kind)
        {
            host = null;
            kind = CardBadgeKind.Seal;
            for (int i = HoverTargets.Count - 1; i >= 0; i--)
            {
                HoverTarget t = HoverTargets[i];
                Control pill = t?.Pill;
                if (pill == null || !GodotObject.IsInstanceValid(pill))
                {
                    HoverTargets.RemoveAt(i);
                    continue;
                }
                if (!pill.Visible) continue;
                // 在树里还要过一遍"整条可见链"（宿主卡被折叠/藏起来时角标不该命中）；
                // 未入树（单测里直接 new 出来的宿主）只按 Visible 判，方便断言几何命中逻辑。
                if (pill.IsInsideTree() && !pill.IsVisibleInTree()) continue;
                if (!CardLayoutHelper.VisualGlobalRect(pill).HasPoint(globalMouse)) continue;

                Control h = t.Host;
                if (h == null || !GodotObject.IsInstanceValid(h)) continue;   // 宿主已释放：视为未命中
                host = h;
                kind = t.Kind;
                return true;
            }
            return false;
        }

        // ============================================================
        // 右下角：指示物数量（纯显示，不接 hover、不吞点击）
        // ============================================================
        private static void ApplyCounters(Control host, IReadOnlyList<string> counterTexts)
        {
            var texts = new List<string>();
            if (counterTexts != null)
                foreach (var t in counterTexts)
                    if (!string.IsNullOrEmpty(t)) texts.Add(t);

            var root = host.GetNodeOrNull<Control>(CounterRootName);
            if (texts.Count == 0) { RemoveNode(host, CounterRootName); return; }

            // 宽度按实际文字估：指示物名字可能很长（"时间标志×10"），固定宽度会把字挤到卡外
            float cardW = host.Size.X > 1f ? host.Size.X : FallbackCardW;
            float need = 0f;
            foreach (var t in texts) need = Mathf.Max(need, EstimateTextWidth(t, CounterFontSize));
            float boxW = Mathf.Min(Mathf.Max(need + 8f, CounterMinBoxW), Mathf.Max(CounterMinBoxW, cardW - 6f));

            if (root == null)
            {
                root = new Control
                {
                    Name = CounterRootName,
                    // 纯显示：不抢 hover、不吞点击（卡的拖拽/点选/双击照常）
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    ZAsRelative = true,
                    ZIndex = 1,
                    AnchorLeft = 1f, AnchorTop = 1f,
                    AnchorRight = 1f, AnchorBottom = 1f,
                };
                host.AddChild(root);
            }
            root.OffsetLeft = -boxW - CounterRightPad;
            root.OffsetRight = -CounterRightPad;

            // 行数变化 ⇒ 整列高度跟着变（自底向上生长，最后一行贴住卡底边）
            root.OffsetTop = -texts.Count * CounterRowH - CounterRightPad;
            root.OffsetBottom = -CounterRightPad;

            var wanted = new List<string>();
            for (int i = 0; i < texts.Count; i++) wanted.Add(CounterNamePrefix + i);
            RemoveStaleChildren(root, wanted);

            for (int i = 0; i < texts.Count; i++)
            {
                string name = CounterNamePrefix + i;
                var label = root.GetNodeOrNull<Label>(name);
                if (label == null)
                {
                    label = new Label
                    {
                        Name = name,
                        MouseFilter = Control.MouseFilterEnum.Ignore,   // 纯显示
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    CardBadgeStyle.Apply(label, CounterFontSize, CardBadgeStyle.BadgeOutline, alignCenter: false);
                    label.HorizontalAlignment = HorizontalAlignment.Right;   // 右下角对齐，多种指示物成列
                    root.AddChild(label);
                }
                label.Visible = true;
                label.Text = texts[i];
                label.AnchorLeft = 0f; label.AnchorRight = 1f;
                label.OffsetLeft = 0f; label.OffsetRight = 0f;
                label.OffsetTop = i * CounterRowH;
                label.OffsetBottom = label.OffsetTop + CounterRowH;
            }
        }

        // ============================================================
        // 卡片中段：横排左对齐的「封印区×N / 附属区×N」胶囊
        // ============================================================
        private static void ApplyRelations(Control host, int attached, int sealedCount, bool registerHover = true)
        {
            var rows = new List<(string name, CardBadgeKind kind, string text, Color color)>();
            if (sealedCount > 0)
                rows.Add((SealName, CardBadgeKind.Seal, $"封印区×{sealedCount}", SealZoneColor));
            if (attached > 0)
                rows.Add((AttachName, CardBadgeKind.Attach, $"附属区×{attached}", AttachZoneColor));

            if (rows.Count == 0) { RemoveNode(host, RelationRootName); return; }

            var root = host.GetNodeOrNull<Control>(RelationRootName);
            if (root == null)
            {
                root = new Control
                {
                    Name = RelationRootName,
                    // 只做布局容器：命中判定由 `TickHover` 直接对胶囊矩形轮询（不经事件冒泡）
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    ZAsRelative = true,
                    ZIndex = 1,
                };
                root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                host.AddChild(root);
            }
            root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

            var wanted = new List<string>();
            foreach (var r in rows) wanted.Add(r.name);
            RemoveStaleChildren(root, wanted);

            // ---- 流式排布：左起排列，放不下就折行（仍然左对齐）----
            float cardW = host.Size.X > 1f ? host.Size.X : FallbackCardW;
            float cardH = host.Size.Y > 1f ? host.Size.Y : FallbackCardH;
            float avail = Mathf.Max(16f, cardW - RelationMargin * 2f);

            var lineOf = new int[rows.Count];
            var xOf = new float[rows.Count];
            var wOf = new float[rows.Count];
            int line = 0;
            float x = 0f;
            for (int i = 0; i < rows.Count; i++)
            {
                float w = PillWidth(rows[i].text);
                if (x > 0f && x + w > avail)
                {
                    line++;
                    x = 0f;
                }
                lineOf[i] = line;
                xOf[i] = x;
                wOf[i] = w;
                x += w + RelationGapX;
            }

            int lineCount = line + 1;
            float blockH = lineCount * RelationPillH + (lineCount - 1) * RelationGapY;
            // 竖直居中于卡面中段（空间不足时贴 RelationMargin，不为负偏移跑到卡外）
            float top = Mathf.Max(RelationMargin, (cardH - blockH) * 0.5f);

            for (int i = 0; i < rows.Count; i++)
            {
                var pill = EnsurePill(host, root, rows[i].name, rows[i].kind, rows[i].text, rows[i].color, registerHover);
                if (pill == null) continue;
                float y = top + lineOf[i] * (RelationPillH + RelationGapY);
                pill.AnchorLeft = 0f; pill.AnchorTop = 0f;
                pill.AnchorRight = 0f; pill.AnchorBottom = 0f;
                pill.OffsetLeft = RelationMargin + xOf[i];
                pill.OffsetRight = pill.OffsetLeft + wOf[i];
                pill.OffsetTop = y;
                pill.OffsetBottom = y + RelationPillH;
            }
        }

        /// <summary>取/建一个胶囊（纯视觉 + 登记进 hover 轮询表）。</summary>
        private static StyleBoxFlat _sealStyle, _attachStyle;

        private static Panel EnsurePill(Control host, Control root, string name, CardBadgeKind kind,
            string text, Color color, bool registerHover = true)
        {
            var pill = root.GetNodeOrNull<Panel>(name);
            if (pill == null)
            {
                pill = new Panel
                {
                    Name = name,
                    // 【2026-10-29】纯视觉：hover 由 `TickHover` 逐帧按 `GetGlobalRect` 轮询判定
                    // （胶囊是排版产物，`mouse_entered` 在"鼠标不动、角标凭空长出来"时不会补发 ⇒
                    //  旧实现会出现"角标在、悬停无反应"，用户实测反馈的正是这个）。Ignore 还顺带保证
                    // 胶囊永远不吞卡的点击/拖拽。
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    ZAsRelative = true,
                    ZIndex = 1,
                };
                var label = new Label
                {
                    Name = PillLabelName,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                label.AddThemeFontSizeOverride("font_size", RelationFontSize);
                label.AddThemeConstantOverride("outline_size", 3);
                label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
                pill.AddChild(label);
                root.AddChild(pill);
            }

            pill.Visible = true;

            // 【2026-10-29 修复·登记自愈】**每次重排都登记/校正**，不再只在"首次建出"那一次登记：
            // 登记表是进程级静态的，视图切视角/重进战场时可能被清空或残留旧宿主；
            // 只登记一次的话，胶囊明明画在屏幕上却永远命中不到（用户实测）。
            // 【2026-11-01】展开面板里的镜像卡只显示、不参与命中 ⇒ registerHover=false 时反注册，
            // 避免"面板里的角标又去开一层面板"。
            if (registerHover) RegisterHoverTarget(pill, host, kind);
            else UnregisterHoverTarget(pill);

            // 幂等短路：文本与配色都没变就不重建 StyleBox（本方法在每次全量排版时都会被调用）
            var lbl = pill.GetNodeOrNull<Label>(PillLabelName);
            bool textSame = lbl != null && string.Equals(lbl.Text, text, System.StringComparison.Ordinal);
            bool colorSame = pill.GetThemeStylebox("panel") is StyleBoxFlat cur && cur.BorderColor == color;
            if (!colorSame)
            {
                ref var sb = ref (color == SealZoneColor ? ref _sealStyle : ref _attachStyle);
                if (!GodotObject.IsInstanceValid(sb) || sb.BorderColor != color)
                {
                    sb = new StyleBoxFlat { BgColor = PillBg, BorderColor = color };
                    sb.SetBorderWidthAll(1);
                    sb.SetCornerRadiusAll(7);
                    sb.SetContentMarginAll(0f);
                }
                pill.AddThemeStyleboxOverride("panel", sb);
                lbl?.AddThemeColorOverride("font_color", color);
            }
            if (!textSame && lbl != null) lbl.Text = text;
            return pill;
        }

        /// <summary>
        /// 把胶囊登记进轮询表（**按节点去重**）：同一胶囊重复登记只校正宿主/种类，不重复追加。
        /// 每次重排都调用 ⇒ 登记表在被清空或换了宿主之后能自动恢复。
        /// </summary>
        private static void RegisterHoverTarget(Control pill, Control host, CardBadgeKind kind)
        {
            if (pill == null || host == null) return;
            for (int i = 0; i < HoverTargets.Count; i++)
            {
                HoverTarget t = HoverTargets[i];
                if (t == null) { HoverTargets[i] = new HoverTarget { Pill = pill, Host = host, Kind = kind }; return; }
                if (!ReferenceEquals(t.Pill, pill)) continue;
                t.Host = host;
                t.Kind = kind;
                return;
            }
            HoverTargets.Add(new HoverTarget { Pill = pill, Host = host, Kind = kind });
        }

        /// <summary>把一个胶囊从轮询表移除（展开面板里的镜像卡用；只显示不命中）。</summary>
        private static void UnregisterHoverTarget(Control pill)
        {
            if (pill == null) return;
            for (int i = HoverTargets.Count - 1; i >= 0; i--)
                if (ReferenceEquals(HoverTargets[i]?.Pill, pill)) HoverTargets.RemoveAt(i);
        }

        /// <summary>
        /// 估算胶囊宽度（CJK 约 1 字宽、西文/数字/× 约 0.55 字宽）。
        /// 不用 `Label.GetMinimumSize()`：本方法会在节点刚 AddChild、尚未排版时被调用，取不到可靠宽度。
        /// </summary>
        private static float PillWidth(string text)
            => Mathf.Ceil(EstimateTextWidth(text, RelationFontSize)) + RelationPadX * 2f;

        /// <summary>粗估一段文字的像素宽度（用于给胶囊/指示物框定尺寸，宁可略宽不可裁字）。</summary>
        private static float EstimateTextWidth(string text, int fontSize)
        {
            float w = 0f;
            if (!string.IsNullOrEmpty(text))
                foreach (char c in text)
                    w += c > 0xFF ? fontSize : fontSize * 0.55f;
            return w;
        }

        /// <summary>
        /// 取宿主卡身上的「封印区 / 附属区」胶囊（没有该胶囊 ⇒ null）。
        ///
        /// 【2026-11-20】给**展开面板里的嵌套悬停**用：面板内的镜像卡是 `registerHover: false`
        /// （不进全局轮询表），但它的胶囊照样画着，面板要靠几何去问"指针压在哪一颗上"。
        /// 节点名是私有实现细节，故由本类统一回答，别处不要自己拼 `"__CardRelations/Seal"`。
        /// </summary>
        public static Control GetRelationPill(Control host, CardBadgeKind kind)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return null;
            string name = kind == CardBadgeKind.Seal ? SealName : AttachName;
            return host.GetNodeOrNull<Control>(RelationRootName + "/" + name);
        }

        /// <summary>清掉本轮不再需要的旧行（如指示物从 2 种减到 1 种、封印被清空）。</summary>
        private static void RemoveStaleChildren(Control root, List<string> wanted)
        {
            if (root == null) return;
            foreach (var child in root.GetChildren())
            {
                if (!(child is Control old)) continue;
                if (wanted.Contains(old.Name.ToString())) continue;
                root.RemoveChild(old);
                old.QueueFree();
            }
        }

        private static void RemoveNode(Control host, string name)
        {
            var node = host.GetNodeOrNull<Control>(name);
            if (node == null) return;
            host.RemoveChild(node);
            node.QueueFree();
        }
    }
}
