using System;
using System.Collections.Generic;
using Godot;
using Script.Data.Cards;

namespace Script.UI
{
    /// <summary>联机触发排序窗口内的一个条目（由 ArenaOl 依据服务端请求构造，窗口只负责展示）。</summary>
    public class OnlineTriggerEntry
    {
        /// <summary>条目身份（用于"逐次入堆叠"多轮请求之间匹配同一触发，通常是来源卡 UID，回退显示名）。</summary>
        public string OptionKey;
        /// <summary>条目名（触发名，单机为 StackEffectInstance.DisplayName）。</summary>
        public string Name;
        /// <summary>效果文本（单机为 StackEffectInstance.DisplayText）。</summary>
        public string EffectText;
        /// <summary>是否强制（强制触发不可放弃，且窗口不可整体放弃）。</summary>
        public bool Mandatory;
        /// <summary>
        /// 来源卡模板（用于显示卡图 + 悬浮整卡浮层；可为 null）。
        /// 【2026-11-07·G6】**不能只收 `PlayerCardData`**：本作的触发大量来自秘社卡与地区卡，
        /// 它们没有 `PlayerTemplate` ⇒ 悬停预览原来一律被"无模板"跳过（用户真机：看不到整卡浮层）。
        /// 改为 `BaseCardData`，三种卡由 `CardHoverPreview.ShowFor` 分别取图（它已经支持这三种）。
        /// </summary>
        public BaseCardData SourceTemplate;
        /// <summary>
        /// 【2026-10-20】来源卡卡图**精确路径**（秘社卡用；玩家卡留空走 UID 前缀约定）。
        /// 秘社卡没有 `PlayerTemplate`，且卡图目录（`CouncilCards/JC`）与 UID 前缀（`MSJC`）不一致，
        /// 客户端无法自推 ⇒ 由 `ArenaOl` 用 `CardArtPath` 算好后塞进来（空＝无卡图）。
        /// </summary>
        public string SourceArtPath;
    }

    /// <summary>
    /// 【联机专用·触发效果排序窗口】**与单机 `TriggerOrderWindow` 完全同构**（2026-10-22 迁移）：
    ///  - **单一效果列表**（左→右 ＝ 先→后入堆叠），**不再有放弃区双区拖拽**；
    ///  - **双击**某条目 → 该效果入堆叠（需选目标则由服务端下发选目标请求）；
    ///  - **「全部入堆叠」**：按列表顺序把**全部**下标一次回包（服务端按序逐条入栈、逐条选目标）；
    ///  - **「放弃剩余效果」**：列表非空且**无强制**时可点 ⇒ 回包 `Cancelled=true` 放弃剩余；
    ///  - **自动关闭**：列表空了就静默关窗（仅 `Hide`、不回包）。
    ///
    /// 为什么改成单列表：单机在 2026-10 已把"双区拖拽"换成"单列表 + 三个入口"（放弃区在实操中
    /// 只是"逐条拖出去"的重复动作，且很容易把条目拖丢）。联机保留旧交互会让同一个玩家在两套模式里
    /// 形成两套肌肉记忆，故本轮对齐；服务端协议**无需改动**（`SelectedIndices` 本来就支持一次多下标）。
    ///
    /// 与单机的差异（仅交互落点，不涉规则）：
    ///  - 单机入堆叠是本地调用；联机把"本次入堆叠的条目下标顺序"回包给服务端，由服务端入栈；
    ///  - 逐次入堆叠会产生多轮请求-响应（`OrderContextId` 相同）→ 本窗口**保持打开**并在新请求到达时刷新条目，
    ///    被入堆叠的条目随即消失（服务端的"剩余集合"里已不含它们）。
    ///
    /// 纪律：本类为纯 View，不引用任何 Manager、不写 Model；提交只回调调用方（ArenaOl → ChoiceResult 上行）。
    /// </summary>
    [GlobalClass]
    public partial class OnlineTriggerOrderWindow : Window
    {
        [Export] public Control OrderZoneContainer;
        /// <summary>【已下线】旧"放弃区"容器。单列表改版后场景不再绑定 ⇒ 恒为 null；
        /// 保留导出仅为让"单机/联机同构"这一事实在代码里可对照（见 `TriggerOrderWindow`）。</summary>
        [Export] public Control DiscardZoneContainer;
        /// <summary>「全部入堆叠」按钮（原「第一张进入堆叠」已下线）。</summary>
        [Export] public Button AllEnterButton;
        /// <summary>「放弃剩余效果」按钮（原文案「完成排序并放弃下方效果」）。</summary>
        [Export] public Button DoneButton;
        [Export] public Label TitleLabel;
        [Export] public Label HintLabel;
        [Export] public Control DragHandle;

        /// <summary>提交"本次入堆叠的条目下标顺序"（下标指向本次请求的条目列表）；窗口不关闭，等服务端下一轮。</summary>
        public Action<List<int>> OnSubmitIndices;
        /// <summary>点「放弃剩余效果」时回调；服务端据此结束本 owner 的排序。</summary>
        public Action OnDone;

        /// <summary>当前排序窗口归属玩家（先手=1 / 后手=2）。</summary>
        public int OwnerPlayerId { get; private set; }

        private TriggerOrderRoot _root;
        private PackedScene _entryScene;
        private string _contextId;
        private readonly List<OnlineTriggerEntry> _entries = new List<OnlineTriggerEntry>();

        // 提交后等服务端下一轮请求期间冻结按钮（带超时兜底，避免服务端异常时窗口卡死）
        private bool _waitingForServer;
        private double _waitSeconds;
        // 等待服务端"下一条消息"（含下一轮排序请求、选目标请求、快照等）的宽限时长。
        // 必须显著大于"服务端两次消息之间"的正常间隔：选目标路径下，玩家可能长时间停留在选目标窗口，
        // 此期间本窗口处于 _waitingForServer 但**不应**被判定为"排序已结束"。
        // 超时后仅恢复按钮可用（不自动关窗）——窗口不能永久冻结，但关窗统一交给"列表为空"判定。
        private const double WaitTimeoutSeconds = 3.0;

        /// <summary>「全部入堆叠」批量在途（提交到服务端应答之间，禁止一切重入）。</summary>
        private bool _batchInProgress;

        public override void _Ready()
        {
            if (AllEnterButton != null) AllEnterButton.Pressed += OnAllEnterPressed;
            if (DoneButton != null) DoneButton.Pressed += OnDonePressed;
            _root = GetNodeOrNull<TriggerOrderRoot>("RootControl");
            if (_root != null) _root.OnOrderZoneChanged += RefreshButtonStates;
            _entryScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/TriggerEntryUI.tscn");

            // 【2026-11-07·G6】窗内专用悬浮浮层（仿 `InvestigationWindow`）：
            // 排序窗是独立 `Window`，有自己的视口与渲染层级。若回退到主视口那份浮层，
            // 坐标会偏出窗口，且 `Window` 永远画在 Control 之上 ⇒ 玩家根本看不见。
            // 命名必须是 `CardPreviewBus.WindowOverlayName`，总线按 `owner.GetWindow()` 解析它。
            var hover = new CardHoverPreview
            {
                Name = CardPreviewBus.WindowOverlayName,
                PreviewScale = 0.8f,   // 窗口高度有限，原尺寸 260×364 会顶到边界
            };
            AddChild(hover);
        }

        /// <summary>
        /// 【G6】条目悬浮预览的唯一驱动：按**几何命中**判断鼠标压着哪个条目。
        ///
        /// 为什么不用 `TriggerEntryUI.MouseEntered`：条目里铺满 `CardArt`（`TextureRect` 默认
        /// `MouseFilter=Stop`），而 Godot 的 `mouse_entered` 只在"可见区域未被其它控件遮挡"时触发
        /// ⇒ 悬停在卡图（也就是最自然的位置）上时父控件收不到信号，整卡浮层永远不弹。
        /// 这里与双击入堆叠共用同一个 `PickEntryAt` 命中源，既不受子控件 mouse_filter 影响，
        /// 也保证"能双击的那块区域"和"能预览的那块区域"完全一致。
        /// </summary>
        private void TickEntryHover()
        {
            TriggerEntryUI hit = null;
            if (Visible && _root != null) hit = _root.PickEntryAt(GetViewport().GetMousePosition());
            if (ReferenceEquals(hit, _hoverEntry)) return;
            _hoverEntry?.HidePreview();
            _hoverEntry = hit;
            _hoverEntry?.ShowPreview();
        }

        /// <summary>当前被鼠标压着的条目（悬浮预览归属；诊断/测试用）。</summary>
        public TriggerEntryUI HoverEntryForTest => _hoverEntry;

        private TriggerEntryUI _hoverEntry;

        public override void _Process(double delta)
        {
            TickEntryHover();   // 【G6】每帧按几何命中决定"鼠标压着哪个条目"
            if (!_waitingForServer) return;
            _waitSeconds += delta;
            if (_waitSeconds < WaitTimeoutSeconds) return;
            // 超时兜底：服务端长时间未再下发任何消息（异常/丢包），窗口不能永久冻结。
            // 注意：**不自动关窗**——「入堆叠」的触发若需选目标，玩家可能在选目标窗口停留很久
            // （选目标上限 60s），此时服务端只是"在等你选目标"，并非排序已结束；若此处关窗会误弃剩余触发。
            // 关窗统一由"列表为空"判定（OpenOrUpdate 收到下一轮请求会复位本计时）。此处仅恢复按钮可用。
            _waitingForServer = false;
            GD.PrintErr("[OnlineTriggerOrderWindow] 等待服务端消息超时，恢复按钮可用（不自动关窗）");
            SetButtonsEnabled(true);
        }

        /// <summary>
        /// 列表为空 → 静默关闭（仅隐藏窗口，**不回包**）。
        /// 正确性前提（项目既定规则）：① 场上无合法目标的效果不会进入排序窗；② 进入堆叠后不可取消。
        /// 故"客户端列表为空"严格等价于"服务端本轮剩余待排序触发为空" → 排序自然结束，直接关窗收尾。
        ///
        /// 与手动「放弃剩余效果」的区别：手动路径走 <see cref="OnDonePressed"/> → `OnDone?.Invoke()` 回包 Cancelled=true；
        /// 本静默路径**只 Hide**，因为每张触发提交时已各自回包过入堆叠顺序，剩余本就为空，无需再发放弃语义。
        /// 若服务端（异常情况下）仍下发同 ctx 的下一轮请求，`ArenaOl` 会重新弹出本窗口（`OpenOrUpdate` 内部 Popup）。
        /// </summary>
        private void TryAutoCloseIfEmpty()
        {
            if (!Visible) return;
            if (_batchInProgress) return;      // 批量在途：由 Submit 收尾自行判定
            if (EntryCount > 0) return;         // 只数存活条目（待删节点不算，见 IsLive）
            GD.Print("[OnlineTriggerOrderWindow] 待排序列表已空 → 静默关闭排序窗口（不回包）");
            _waitingForServer = false;
            _waitSeconds = 0;
            PopupTransition.Close(this);
        }

        // 与单机 TriggerOrderWindow 完全对称：用 Window 自身的 _Input（全局输入）驱动条目交互，
        // 不受子 Control 的 mouse_filter 限制。仅命中条目或正在拖拽时才 SetInputAsHandled，避免吞掉其它输入。
        public override void _Input(InputEvent @event)
        {
            if (!Visible || _root == null) return;
            bool interactive = !_waitingForServer && !_batchInProgress;
            var globalMouse = GetViewport().GetMousePosition();
            if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    if (!interactive) return;
                    // 双击条目 ＝ 该效果入堆叠（先于拖拽拾取判定，避免第二次按下被当成新拖拽）。
                    if (mb.DoubleClick)
                    {
                        var hit = _root.PickEntryAt(globalMouse);
                        if (hit != null)
                        {
                            OnEntryDoubleClicked(hit);
                            GetViewport().SetInputAsHandled();
                            return;
                        }
                    }
                    if (_root.BeginEntryDrag(globalMouse)) GetViewport().SetInputAsHandled();
                }
                else if (_root.IsEntryDragging)
                {
                    _root.EndEntryDrag(globalMouse);
                    GetViewport().SetInputAsHandled();
                }
            }
            else if (@event is InputEventMouseMotion && _root.IsEntryDragging)
            {
                _root.MoveEntryDrag(globalMouse);
                GetViewport().SetInputAsHandled();
            }
        }

        /// <summary>双击条目：提交**单条**下标（该效果入堆叠）。
        /// 条目**不在此处移除**——由 `Submit` 统一移除并等服务端下一轮刷新；
        /// 若该触发需要选目标而被取消，服务端会把它留在"剩余集合"里随下一轮请求重新出现。</summary>
        private void OnEntryDoubleClicked(TriggerEntryUI entry)
        {
            if (entry == null || _waitingForServer || _batchInProgress) return;
            if (!(entry.TriggerData is int idx)) return;
            GD.Print($"[OnlineTriggerOrderWindow] 双击入堆叠: {entry.NameLabel?.Text}（下标 {idx}）");
            Submit(new List<int> { idx });
        }

        /// <summary>
        /// 打开或刷新排序窗口。contextId 相同＝同一 owner 的同一轮排序（逐次入堆叠的多轮请求）→ 复用本窗口；
        /// contextId 不同＝新的排序轮次。
        /// </summary>
        public void OpenOrUpdate(string contextId, int ownerPlayerId, List<OnlineTriggerEntry> entries)
        {
            if (!string.Equals(_contextId, contextId, StringComparison.Ordinal))
                _contextId = contextId;
            OwnerPlayerId = ownerPlayerId;

            _entries.Clear();
            if (entries != null) _entries.AddRange(entries);

            RebuildEntries();

            if (!Visible)
            {
                // 【2026-10-20】居中唯一实现（原先取自身视口 ⇒ 落在屏幕左上角）
                WindowCenter.PopupCentered(this);
            }

            _waitingForServer = false;
            _waitSeconds = 0;
            _batchInProgress = false;          // 新一轮请求到达 ⇒ 上一批已在服务端落地
            SetButtonsEnabled(true);           // 复位外部禁用态（上一轮可能被协调器关过）
            // 边界兜底：服务端下发的条目列表为空（理论上不会，但防御上游异常）→ 列表空 → 静默关闭。
            TryAutoCloseIfEmpty();
        }

        /// <summary>按当前条目列表重建条目节点（单列表：全部放进 `OrderZoneContainer`）。</summary>
        private void RebuildEntries()
        {
            if (_root == null || _entryScene == null) return;

            var uis = new List<TriggerEntryUI>();
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e == null) continue;
                var ui = _entryScene.Instantiate<TriggerEntryUI>();
                // TriggerData 只作为"下标载体"（TriggerOrderRoot 不读取它），回包时据此得到服务端 OptionUids 的下标。
                ui.Setup(e.Name ?? "触发", e.EffectText ?? "", e.Mandatory, i, e.SourceTemplate, e.SourceArtPath);
                uis.Add(ui);
            }
            _root.Setup(uis);
            _root.ArrangeOrderZone();
        }

        /// <summary>列表里**存活**的条目（`QueueFree` 只到帧末才真正摘除 ⇒ 待删节点必须跳过，
        /// 否则刷新当帧会被当成"还在列表里"，把按钮状态与下发给服务端的下标都算错）。</summary>
        private static bool IsLive(Node n)
            => n != null && GodotObject.IsInstanceValid(n) && !n.IsQueuedForDeletion();

        /// <summary>当前列表条目（按左→右顺序）对应的请求下标。</summary>
        private List<int> CurrentOrderIndices()
        {
            var list = new List<int>();
            if (OrderZoneContainer == null) return list;
            foreach (var c in OrderZoneContainer.GetChildren())
                if (c is TriggerEntryUI t && IsLive(t) && t.TriggerData is int idx) list.Add(idx);
            return list;
        }

        /// <summary>列表里的存活节点数（判定"列表是否为空"用）。口径＝场景容器内非待删子节点，
        /// 与 `GetChildCount()` 同义，只多剔除已标删的（见 <see cref="IsLive"/>）。</summary>
        private int EntryCount
        {
            get
            {
                if (OrderZoneContainer == null) return 0;
                int n = 0;
                foreach (var c in OrderZoneContainer.GetChildren())
                    if (IsLive(c)) n++;
                return n;
            }
        }

        /// <summary>列表内是否存在强制效果（强制触发不可放弃 ⇒ 「放弃剩余效果」置灰）。</summary>
        private bool AnyMandatory()
        {
            if (OrderZoneContainer == null) return false;
            foreach (var c in OrderZoneContainer.GetChildren())
                if (c is TriggerEntryUI t && IsLive(t) && t.IsMandatory) return true;
            return false;
        }

        /// <summary>
        /// 刷新按钮状态并做"列表为空"自动关闭判定。
        /// 绑定到 `TriggerOrderRoot.OnOrderZoneChanged`（条目拖拽重排后）；同时对外暴露，
        /// 便于测试与调用方在条目集合变更后主动驱动一次刷新。
        /// </summary>
        public void RefreshButtonStates()
        {
            ApplyButtonStates();
            TryAutoCloseIfEmpty();
        }

        /// <summary>
        /// 外部注入"整体是否可交互"（保留既有签名，`ArenaOl` 与测试仍按此调用）。
        /// 内部口径与单机一致：可交互 = 外部允许 且 不在等待服务端 且 不在批量流程中。
        /// </summary>
        public void SetButtonsEnabled(bool enabled)
        {
            _externalEnabled = enabled;
            ApplyButtonStates();
        }

        private bool _externalEnabled = true;

        /// <summary>按当前状态重算两个按钮与拖拽冻结（唯一收口，避免散落的 Disabled 赋值）。
        /// · 全部入堆叠：可交互 且 列表非空；
        /// · 放弃剩余效果：可交互 且 列表非空 且 **无强制**。</summary>
        private void ApplyButtonStates()
        {
            bool interactive = _externalEnabled && !_waitingForServer && !_batchInProgress;
            bool hasEntries = EntryCount > 0;
            if (AllEnterButton != null) AllEnterButton.Disabled = !interactive || !hasEntries;
            if (DoneButton != null) DoneButton.Disabled = !interactive || !hasEntries || AnyMandatory();
            _root?.SetDragFrozen(!interactive);
        }

        /// <summary>「全部入堆叠」：按列表左→右顺序把**全部**下标一次提交。
        /// 服务端对 `SelectedIndices` 本来就支持多下标（按序逐条 `EnsureTargetThenPushAsync`），故协议无需改动。</summary>
        private void OnAllEnterPressed()
        {
            if (_waitingForServer || _batchInProgress) return;   // 重入防护
            var indices = CurrentOrderIndices();
            if (indices.Count == 0) return;
            _batchInProgress = true;
            ApplyButtonStates();                                 // 冻结按钮与拖拽（批量期间不让改顺序）
            GD.Print($"[OnlineTriggerOrderWindow] 全部入堆叠：{indices.Count} 条（按序 {string.Join(",", indices)}）");
            Submit(indices);
        }

        private void OnDonePressed()
        {
            if (_waitingForServer || _batchInProgress) return;
            if (EntryCount == 0) return;                          // 空列表本应已自动关窗
            if (AnyMandatory())
            {
                GD.Print("[OnlineTriggerOrderWindow] 放弃剩余效果被忽略：列表内存在强制效果");
                return;
            }
            GD.Print("[OnlineTriggerOrderWindow] 放弃剩余效果");
            PopupTransition.Close(this);
            OnDone?.Invoke();
        }

        /// <summary>提交本次入堆叠的下标顺序：冻结按钮、移除已提交条目、回调调用方（等服务端下一轮）。</summary>
        private void Submit(List<int> indices)
        {
            if (indices == null || indices.Count == 0) return;
            var submitted = new HashSet<int>(indices);
            var children = OrderZoneContainer?.GetChildren();
            if (children != null)
            {
                // `GetChildren()` 返回快照数组 ⇒ 遍历中摘除节点是安全的。
                foreach (var child in children)
                {
                    if (!(child is TriggerEntryUI t)) continue;
                    if (!IsLive(t)) continue;   // 上一轮已标删的节点：别重复摘/重复匹配下标
                    if (!(t.TriggerData is int idx) || !submitted.Contains(idx)) continue;
                    t.GetParent()?.RemoveChild(t);
                    t.QueueFree();
                }
            }
            _root?.ArrangeOrderZone();

            _waitingForServer = true;
            _waitSeconds = 0;
            ApplyButtonStates();
            OnSubmitIndices?.Invoke(indices);

            // 提交并移除条目后：若列表已空（＝本轮全部处理完）→ 静默关闭排序窗口（不回包）。
            // 服务端若仍有剩余（异常兜底）会下发同 ctx 下一轮请求 → ArenaOl 重新弹出并刷新。
            if (EntryCount == 0)
            {
                _batchInProgress = false;
                TryAutoCloseIfEmpty();
            }
        }

        /// <summary>关闭窗口（新的排序轮次由 ArenaOl 决定：不同 contextId 时销毁重建）。</summary>
        public void CloseAndFree()
        {
            if (!GodotObject.IsInstanceValid(this)) return;
            PopupTransition.Close(this, free: true);
        }
    }
}
