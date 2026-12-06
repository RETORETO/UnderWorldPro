using Godot;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>
    /// 触发排序窗口（`OnlineTriggerOrderWindow`）内的根 Control，负责触发条目的排布与拖拽计算。
    /// 与 InvestigationWindow 的结构一致：拖拽排序的鼠标接管由窗口（Window）的
    /// _Input（全局输入）统一驱动，本类只暴露 Pick/Move/Drop 方法，用 GetViewport().GetMousePosition()
    /// 传入的全局坐标做命中与落点计算（与 InvestigationWindow._Input 完全对称）。
    ///
    /// 【2026-11-23】条目排布＝**永远单行**：放得下居中平铺，放不下压缩步长叠排（右卡压左卡），
    /// 观感与手牌区/资产区一致；不再折行。纯 UI，不碰触发判定与入堆叠顺序语义。
    /// </summary>
    [GlobalClass]
    public partial class TriggerOrderRoot : Control
    {
        [Export] public Control OrderZoneContainer;
        [Export] public Control DiscardZoneContainer;
        [Export] public Control DragHandle;

        // ==================== 条目几何【唯一真源】 ====================
        // 与 `Scenes/UI/TriggerEntryUI.tscn` 的 custom_minimum_size / offset_right-bottom 同值。
        // 排布、落点下标计算都只认这三个常量，别在别处再写 110/150/14。
        /// <summary>单条触发卡宽度（＝条目场景的 custom_minimum_size.X）。</summary>
        public const float EntryWidth = 110f;
        /// <summary>单条触发卡高度（＝条目场景的 custom_minimum_size.Y）。</summary>
        public const float EntryHeight = 150f;
        /// <summary>放得下时相邻条目的间距（露出的空白缝）。</summary>
        public const float EntryGap = 14f;

        private List<TriggerEntryUI> _entries = new();

        /// <summary>条目在 OrderZone / DiscardZone 间移动后触发，供 TriggerOrderWindow 刷新按钮状态
        /// （如：有卡离开 OrderZone 后是否需要允许"完成排序/放弃剩余触发"）。</summary>
        public System.Action OnOrderZoneChanged;

        // 整体拖动窗口用的状态
        private bool _dragging = false;
        private Vector2 _dragOffset;

        // 条目拖拽状态
        private TriggerEntryUI _dragEntry;
        private Vector2 _entryDragOffset;
        private Control _dragFromZone;

        // 拖拽冻结标志：选目标窗口打开期间由 TriggerOrderWindow.SetButtonsEnabled 联动置 true，
        // 与三个按钮禁用同步，禁止拾取/移动条目以及整体拖动窗口（修复：选目标期间仍可拖拽条目的问题）。
        private bool _dragFrozen;

        public override void _Ready()
        {
            if (DragHandle != null)
            {
                DragHandle.GuiInput += OnDragHandleGuiInput;
                DragHandle.MouseFilter = Control.MouseFilterEnum.Stop;
            }
            // 让 Panel 与两个 Zone 不消费鼠标事件；条目拖拽改由 TriggerOrderWindow._Input（全局输入）驱动，
            // 因此本 RootControl 不再需要 _GuiInput，保持默认（tscn 中 mouse_filter=Pass）即可。
            var panel = GetNodeOrNull<Control>("Panel");
            if (panel != null) panel.MouseFilter = MouseFilterEnum.Pass;
            if (OrderZoneContainer != null) OrderZoneContainer.MouseFilter = MouseFilterEnum.Pass;
            if (DiscardZoneContainer != null) DiscardZoneContainer.MouseFilter = MouseFilterEnum.Pass;
        }

        /// <summary>由窗口 Open 调用，注入待排序条目（全部进 OrderZone，单行叠排）。</summary>
        public void Setup(List<TriggerEntryUI> entries)
        {
            _entries = entries;
            ClearContainer(OrderZoneContainer);
            ClearContainer(DiscardZoneContainer);
            foreach (var e in entries)
            {
                e.Set("layout_mode", 0);
                e.Set("size_flags_horizontal", 0);
                e.CustomMinimumSize = new Vector2(EntryWidth, EntryHeight);
                e.MouseFilter = MouseFilterEnum.Pass;
                e.CurrentZone = 1;
                OrderZoneContainer.AddChild(e);
            }
            ArrangeOrderZone();
        }

        // ===== 整体窗口拖动（DragHandle）=====
        private void OnDragHandleGuiInput(InputEvent @event)
        {
            if (_dragFrozen) return;   // 选目标期间冻结：禁止整体拖动窗口
            if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed) { _dragging = true; _dragOffset = GetGlobalMousePosition() - GlobalPosition; }
                else _dragging = false;
            }
            else if (@event is InputEventMouseMotion mm && _dragging)
            {
                GlobalPosition = GetGlobalMousePosition() - _dragOffset;
            }
        }

        // ===== 条目拖拽（由 TriggerOrderWindow._Input 统一驱动，与 InvestigationWindow 对称）=====
        public bool IsEntryDragging => _dragEntry != null;

        /// <summary>由 TriggerOrderWindow.SetButtonsEnabled 联动调用：选目标窗口打开期间冻结所有拖拽。
        /// 冻结时若正在拖拽则立即归位，避免残留半拖状态。</summary>
        public void SetDragFrozen(bool frozen)
        {
            _dragFrozen = frozen;
            if (frozen && _dragEntry != null)
            {
                // 立即结束当前拖拽并归位
                _dragEntry.ZIndex = 0;
                _dragEntry = null;
                _dragFromZone = null;
                ArrangeOrderZone();
            }
        }

        /// <summary>尝试在全局坐标 globalMouse 处拾取一个条目并开始拖拽。返回是否命中。</summary>
        public bool BeginEntryDrag(Vector2 globalMouse)
        {
            if (_dragFrozen) return false;  // 选目标期间冻结：禁止拾取新条目
            if (_dragging) return false; // 整体窗口拖动进行中，不抢条目拖拽
            var hit = PickEntryAt(globalMouse);
            if (hit == null) return false;
            _dragEntry = hit;
            _dragFromZone = hit.GetParent() as Control;
            _entryDragOffset = globalMouse - _dragEntry.GlobalPosition;
            _dragEntry.ZIndex = Layers.TriggerOrderDrag;   // 层号由 Script.UI.Layers 统一分配
            GD.Print($"[触发排序] 开始拖拽条目 Name={_dragEntry.NameLabel?.Text} from={(_dragFromZone == OrderZoneContainer ? "Order" : "Discard")}");
            return true;
        }

        public void MoveEntryDrag(Vector2 globalMouse)
        {
            if (_dragFrozen || _dragEntry == null) return;
            _dragEntry.GlobalPosition = globalMouse - _entryDragOffset;
        }

        public void EndEntryDrag(Vector2 globalMouse)
        {
            if (_dragEntry == null) return;
            DropEntryAt(globalMouse);
            _dragEntry = null;
            _dragFromZone = null;
        }

        /// <summary>命中测试：返回全局坐标处的条目（ZIndex 最高者）。供窗口做双击判定复用（原为私有）。</summary>
        public TriggerEntryUI PickEntryAt(Vector2 globalMouse)
        {
            TriggerEntryUI best = null;
            int bestZ = int.MinValue;
            foreach (var zone in new[] { OrderZoneContainer, DiscardZoneContainer })
            {
                if (zone == null) continue;
                foreach (var c in zone.GetChildren())
                {
                    if (c is TriggerEntryUI t && t.Visible && IsLive(t))
                    {
                        var r = new Rect2(t.GlobalPosition, t.Size);
                        if (r.HasPoint(globalMouse) && t.ZIndex >= bestZ) { best = t; bestZ = t.ZIndex; }
                    }
                }
            }
            GD.Print($"[触发排序] PickEntryAt 命中={(best != null ? best.NameLabel?.Text : "null")} pos={globalMouse}");
            return best;
        }
        private void DropEntryAt(Vector2 globalMouse)
        {
            GD.Print($"[触发排序] 松开拖拽 落点={globalMouse}");
            var orderRect = OrderZoneContainer.GetGlobalRect();

            // 【2026-10·触发窗口改造】单机新排序窗口只有一个列表（DiscardZoneContainer == null）：
            // 此时条目只能回到列表，不做放弃区判定（联机窗仍注入放弃区，行为不变）。
            if (DiscardZoneContainer == null)
            {
                DropIntoZone(OrderZoneContainer, globalMouse);
                return;
            }

            var discardRect = DiscardZoneContainer.GetGlobalRect();
            GD.Print("[触发排序] OrderRect=" + RectText(orderRect) + " DiscardRect=" + RectText(discardRect));
            GD.Print("[触发排序] OrderSize=" + VecText(OrderZoneContainer.Size)
                   + " DiscardSize=" + VecText(DiscardZoneContainer.Size));

            Control targetZone = null;
            bool inOrder = orderRect.HasPoint(globalMouse);
            bool inDiscard = discardRect.HasPoint(globalMouse);
            if (inDiscard) targetZone = DiscardZoneContainer;        // 优先放弃区，避免与堆叠区重叠时误判
            else if (inOrder) targetZone = OrderZoneContainer;
            else
            {
                // 都不命中：选鼠标中心更近的 zone（更稳健，避免布局偏差导致无法归位/丢弃）
                float dOrder = globalMouse.DistanceTo(orderRect.GetCenter());
                float dDiscard = globalMouse.DistanceTo(discardRect.GetCenter());
                targetZone = dDiscard < dOrder ? DiscardZoneContainer : OrderZoneContainer;
                GD.Print($"[触发排序] 落点未命中任何zone，按中心距离选择 nearest={(targetZone == DiscardZoneContainer ? "Discard" : "Order")}");
            }

            if (targetZone == DiscardZoneContainer && _dragEntry.IsMandatory)
            {
                GD.Print($"[DIAG TriggerOrderRoot] 强制触发不可放入放弃区，归位");
                ArrangeOrderZone();
                return;
            }

            DropIntoZone(targetZone, globalMouse);
        }

        /// <summary>把正在拖拽的条目放入 targetZone（必要时迁移父节点 + 计算插入位），随后重排并通知外层。</summary>
        private void DropIntoZone(Control targetZone, Vector2 globalMouse)
        {
            if (targetZone == null) { ArrangeOrderZone(); return; }
            if (_dragEntry.GetParent() != targetZone)
            {
                _dragEntry.GetParent()?.RemoveChild(_dragEntry);
                targetZone.AddChild(_dragEntry);
            }

            int insertIndex = GetInsertIndex(targetZone, globalMouse);
            int currentIndex = -1;
            var children = targetZone.GetChildren();
            for (int k = 0; k < children.Count; k++)
            {
                if (children[k] == _dragEntry) { currentIndex = k; break; }
            }
            if (currentIndex >= 0 && currentIndex != insertIndex)
                targetZone.MoveChild(_dragEntry, insertIndex);

            _dragEntry.CurrentZone = (targetZone == OrderZoneContainer) ? 1 : 2;
            GD.Print($"[触发排序] 落点结果 zone={(targetZone == OrderZoneContainer ? "Order" : "Discard")} IsMandatory={_dragEntry.IsMandatory}");
            ArrangeOrderZone();
            OnOrderZoneChanged?.Invoke();
        }

        // ==================== 单行叠排几何（唯一实现） ====================
        // 【2026-11-23·用户口径】待排序触发**只排一行**：放得下就居中平铺，放不下就压缩步长让
        // 相邻卡**部分重叠**（右卡压左卡），与手牌区 / 资产区 `CardLayoutHelper.LayoutCardsEvenly`
        // 同一套观感。旧实现在容器宽度不够时**折成多行** —— 触发一多整窗被行高撑开、左右顺序反而
        // 读不出来（左→右＝先→后的语义被行切断）。

        /// <summary>
        /// 单行排布的**步长**（相邻条目左缘的 X 差）。
        /// 放得下 ＝ <see cref="EntryWidth"/> + <see cref="EntryGap"/>；放不下 ＝ 压缩到整排恰好等于容器宽
        /// （步长 &lt; 卡宽 ⇒ 相邻卡部分重叠，每张仍露出 `step` 宽的一条）。
        /// </summary>
        public static float RowStep(int count, float containerWidth)
        {
            if (count <= 1) return EntryWidth + EntryGap;
            // 尚未完成布局（Size 还是 0）：按"放得下"排，绝不能把整排叠到同一个点上。
            if (containerWidth <= 0f) return EntryWidth + EntryGap;
            float usable = containerWidth - EntryWidth;
            if (usable <= 0f) return 0f;                 // 容器比一张卡还窄：极限重叠（只露最右一张）
            return Mathf.Min(EntryWidth + EntryGap, usable / (count - 1f));
        }

        /// <summary>第 <paramref name="index"/> 条条目的左缘 X（容器局部坐标）——整排水平居中。</summary>
        public static float EntryLeftX(int index, int count, float containerWidth)
        {
            int n = Mathf.Max(1, count);
            float step = RowStep(n, containerWidth);
            float total = EntryWidth + step * (n - 1);
            float startX = Mathf.Max(0f, (containerWidth - total) * 0.5f);
            return startX + index * step;
        }

        private int GetInsertIndex(Control zone, Vector2 globalMouse)
        {
            if (zone == null) return 0;

            int count = 0;
            foreach (var c in zone.GetChildren())
                if (c is TriggerEntryUI t && IsLive(t)) count++;
            if (count <= 1) return 0;

            float step = RowStep(count, zone.Size.X);
            if (step <= 0.01f) return 0;                  // 极限重叠：无从判定，按最前插入

            // 落点所在的那条"露出来的带"＝它的插入位。旧实现按 `卡宽+间距` 切格，叠排后格子比卡窄，
            // 必须同步改用真实步长，否则拖到右半排会落到左侧好几格。
            float localX = globalMouse.X - zone.GetGlobalRect().Position.X;
            float first = EntryLeftX(0, count, zone.Size.X);
            int idx = Mathf.FloorToInt((localX - first) / step);
            return Mathf.Clamp(idx, 0, count - 1);
        }

        /// <summary>
        /// 条目是否"还活着"。`QueueFree()` 只**标记**删除、真正摘除要等帧末 ⇒ 同一帧内待删节点仍是
        /// 容器的子节点。计数（排布条数）、命中、落点下标都必须跳过它们，否则：
        /// 排序窗上一轮的旧条目会和新条目一起被数进去，新条目分到后半排的下标 ⇒
        /// **剩下的效果整体偏向框内右侧**（2026-11-23 用户实测的双击入堆叠后偏右）。
        /// </summary>
        private static bool IsLive(TriggerEntryUI t)
            => t != null && GodotObject.IsInstanceValid(t) && !t.IsQueuedForDeletion();

        /// <summary>手动锚点排布各 Zone 内条目（父是普通 Control，不自动布局）。
        /// 【2026-10】DiscardZoneContainer 可为 null（单列表排序窗口只有 OrderZone）。
        /// 【2026-11-23】无论多少条**只排一行**，超宽时压缩步长叠排（见 <see cref="RowStep"/>）。</summary>
        public void ArrangeOrderZone()
        {
            foreach (var zone in new[] { OrderZoneContainer, DiscardZoneContainer })
            {
                if (zone == null) continue;
                var items = new List<TriggerEntryUI>();
                foreach (var c in zone.GetChildren())
                    if (c is TriggerEntryUI t && IsLive(t)) items.Add(t);
                int n = items.Count;
                if (n == 0) continue;

                float containerW = zone.Size.X;
                float containerH = zone.Size.Y;
                float startY = Mathf.Max(0f, (containerH - EntryHeight) * 0.5f);

                for (int i = 0; i < n; i++)
                {
                    var it = items[i];
                    float x = EntryLeftX(i, n, containerW);
                    it.AnchorLeft = 0; it.AnchorTop = 0; it.AnchorRight = 0; it.AnchorBottom = 0;
                    it.OffsetLeft = x;
                    it.OffsetTop = startY;
                    it.OffsetRight = x + EntryWidth;
                    it.OffsetBottom = startY + EntryHeight;
                    // 🔴 右卡压左卡：必须显式给层号，不能只靠子节点顺序。
                    //  ① 叠排后鼠标压在两卡交界处时 `PickEntryAt` 靠 ZIndex 取"看得见的那张"（右卡）；
                    //  ② 拖拽会把层号抬到 `Layers.TriggerOrderDrag`(1500)，若这里不复位，拖过一次的条目
                    //     就永久压在最上层、交界处的双击/悬停永远命中它。
                    it.ZIndex = i;
                    it.MouseFilter = MouseFilterEnum.Pass;
                }
            }
        }

        /// <summary>清空容器。🔴 **必须先 `RemoveChild` 再 `QueueFree`**：`QueueFree` 只到帧末才真正删除，
        /// 只标不摘的话旧条目在本帧内仍是子节点 —— 紧接着的 <see cref="ArrangeOrderZone"/> 会把
        /// "旧的+新的"一起数进条数，新条目只能占后半排 ⇒ 剩下的效果整体偏到右侧。</summary>
        private void ClearContainer(Node container)
        {
            if (container == null) return;
            foreach (var c in container.GetChildren())
            {
                container.RemoveChild(c);
                c.QueueFree();
            }
        }

        /// <summary>
        /// 【Web 红线·2026-11-12】`Vector2` / `Rect2` **不得直接插值进日志**：
        /// 向量与浮点的格式化都要取 `NumberFormatInfo.NumberDecimalSeparator`，在 browser-wasm 上
        /// 直接 `Aborted()` + `RuntimeError: unreachable`（与 `Script/IO/WebSafeText.cs` 类头同一路径）。
        /// 本类两行拖拽落点取证日志原先正是 `$"{orderRect}"` / `$"{...Size}"`，一拖就崩。
        /// </summary>
        private static string VecText(Vector2 v)
            => "(" + Script.IO.WebSafeText.Int(Mathf.RoundToInt(v.X)) + ","
                   + Script.IO.WebSafeText.Int(Mathf.RoundToInt(v.Y)) + ")";

        /// <summary>`Rect2` → `(x,y,w,h)`，全程只走整数格式化（见 <see cref="VecText"/>）。</summary>
        private static string RectText(Rect2 r)
            => "(" + Script.IO.WebSafeText.Int(Mathf.RoundToInt(r.Position.X)) + ","
                   + Script.IO.WebSafeText.Int(Mathf.RoundToInt(r.Position.Y)) + ","
                   + Script.IO.WebSafeText.Int(Mathf.RoundToInt(r.Size.X)) + ","
                   + Script.IO.WebSafeText.Int(Mathf.RoundToInt(r.Size.Y)) + ")";
    }
}
