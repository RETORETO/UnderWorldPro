using Godot;
using Script.Game.Entities;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>
    /// 【联机专用·牌库区】显示"卡背堆叠 + 剩余数"，与单机 DeckZone 视觉一致但不依赖卡模板：
    /// 用 `CardUI.Setup(null)` 只画卡背，因此可安全渲染**信息隔离**下的隐藏占位（对手牌库/地区牌堆）。
    ///
    /// 为什么不复用单机 `DeckZone`：它按 `CardInstance` 真实模板渲染卡面（`Setup(instance)`），
    /// 遇到无模板的隐藏占位会走"PlayerTemplate 为 null"的错误分支；为避免改动单机 UI 类，这里新建联机组件。
    /// </summary>
    [GlobalClass]
    public partial class OnlineDeckZone : Control
    {
        [Export] private Control _cardContainer;   // 卡背摆放容器（与 DeckZone 场景同名导出，便于复用节点路径）
        [Export] private Label _countLabel;        // 剩余牌数

        private readonly List<CardUI> _backs = new List<CardUI>();
        private PackedScene _cardUIScene;

        // 【P0】联机牌库/地区牌堆同样是缩略牌堆（面板 100×140），刻意小于战场卡 140×196；
        // CustomMinimumSize 与 Size 必须同设，否则被 CardUI 的 140×196 最小尺寸钳回。
        // 【2026-11-04·M5】尺寸真源移到 `CardLayoutHelper.DECK_CARD_*`（换区尺寸过渡要按它算比例）。
        private const float CARD_WIDTH = CardLayoutHelper.DECK_CARD_WIDTH;
        private const float CARD_HEIGHT = CardLayoutHelper.DECK_CARD_HEIGHT;
        private const float PILE_OFFSET = 0.5f;    // 堆叠错位基准（视觉上像一叠牌）
        private const float PILE_MAX_SHIFT = 10f;  // 总错位封顶：张数再多也不让整叠斜出面板

        internal bool BatchBacks { get; init; } = OS.HasFeature("web");
        private DeckBackLayer _batch;
        public int Count => BatchBacks ? _batch?.Count ?? 0 : _backs.Count;

        private void DrawBacks(int count)
        {
            if (_batch == null)
            {
                _batch = new DeckBackLayer();
                (_cardContainer ?? this).AddChild(_batch);
            }
            _batch.SetPile(CardUI.CardBackTexture(), new Vector2(CARD_WIDTH, CARD_HEIGHT), count);
            UpdateCount();
        }

        /// <summary>
        /// 【LC001 西比尔·2026-11-08】"随时检视你的牌库顶牌"的**取卡委托**（null＝无权检视/不显示）。
        /// 由 `ArenaOl` 在应用快照时按 `GameSnapshot.DeckTopReveal` 注入——只有**该座位本人**会拿到值，
        /// 且只指向**顶那一张**。判定与数据都在模型层（`DeckTopInspectRule` / `SnapshotFilter`），
        /// 本组件只负责"悬浮 → 弹整卡图预览"，不写任何规则。
        /// </summary>
        public System.Func<CardInstance> TopPeekProvider;

        public override void _Ready()
        {
            // 只借 enter/exit 信号，不吞点击（Pass）：牌库面板下方没有别的交互，但保持"不改变既有输入路径"
            MouseFilter = MouseFilterEnum.Pass;
            // 【FIX07·2026-11-14】卡背容器同样是**纯装饰**：它盖在本面板之上，
            // Godot 的 `mouse_entered` 只发给最上层接收鼠标的控件、不上冒 ⇒ 容器 (Pass)
            // 命中后本面板的 `MouseEntered` 依然不触发（实测命中控件就是 `CardContainer`）。
            // 一并让开，命中链才落到本面板（理由与 `CreateBack` 里的 `MouseFilter=Ignore` 同源）。
            if (_cardContainer != null && _cardContainer != this)
                _cardContainer.MouseFilter = MouseFilterEnum.Ignore;
            MouseEntered += OnPeekEntered;
            MouseExited += OnPeekExited;
        }

        private void OnPeekEntered()
        {
            var card = TopPeekProvider?.Invoke();
            if (card == null) return;
            // 走与卡牌同一套悬浮预览（含可见性判定）；锚点＝本面板
            CardPreviewBus.RequestHover(this, card, GetGlobalRect(), PreviewSide.Right);
        }

        private void OnPeekExited() => CardPreviewBus.EndHover(this);

        /// <summary>清空卡背节点。</summary>
        public void Clear()
        {
            if (BatchBacks)
            {
                _batch?.SetPile(null, Vector2.Zero, 0);
                UpdateCount();
                return;
            }
            var container = _cardContainer ?? this;
            // 🔴 **先摘再 QueueFree**：QueueFree 只排队到帧末，同一帧内旧节点仍算子节点
            // （`Count`/`GetChildren` 会把它们数进去 ⇒ "记录 8 实际 9"的假象与重影）。
            foreach (var b in _backs)
                if (b != null && GodotObject.IsInstanceValid(b))
                {
                    if (b.GetParent() == container) container.RemoveChild(b);
                    b.QueueFree();
                }
            _backs.Clear();

            // 兜底：容器里可能还有**不是本组件建的** `CardUI`（换视角、被别处清过、上一局残留）。
            // 全量重建的语义就是"这里只该有我要的那些"，不摘干净就会出现多一层牌。
            foreach (Node child in container.GetChildren())
                if (child is CardUI stray && GodotObject.IsInstanceValid(stray))
                {
                    container.RemoveChild(stray);
                    stray.QueueFree();
                }
        }

        /// <summary>按数量渲染卡背（联机牌库/地区牌堆都只暴露数量）。</summary>
        public void Initialize(int count, PackedScene cardUIScene)
        {
            _cardUIScene = cardUIScene;
            Clear();
            if (_cardUIScene == null) { UpdateCount(); return; }

            if (BatchBacks) { DrawBacks(count); return; }
            for (int i = 0; i < count; i++) _backs.Add(CreateBack(i));
            Relayout();
            UpdateCount();
        }

        /// <summary>
        /// 【4-1b·2026-11-13】把卡背数量**增量**调整到 <paramref name="count"/>：只增/删差量节点，不整段重建。
        ///
        /// 为什么需要它：`--wp-timing2` 实测（132 份快照，botvsbot）一次重建中位 **226ms**，其中
        /// **牌库 244~268ms（≈55%，最大的头）**，玩家区只有 43~77ms。牌库卡背是纯装饰（恒背面、
        /// 不可拖拽），但它按"每张牌一个 `CardUI`"建节点 —— 两个牌库合起来约 90 个，而 4-1 的
        /// "张数不变即跳过"在**抽牌/出牌**（每回合都在发生）时就失效，于是每份快照重来 90 次 `Instantiate`
        /// ＋`Setup`。抽一张只该新建 **1** 个节点。
        ///
        /// 安全性：位置/层序**全量重排**（`i*step` 依赖总数，必须重算），但那是纯属性赋值，比实例化便宜两个数量级；
        /// 容器里若还混着不是本组件建的 `CardUI`（换视角/被别处清过），直接退回 <see cref="Initialize"/> 全量重建。
        /// </summary>
        public void AdjustTo(int count, PackedScene cardUIScene)
        {
            if (cardUIScene != null) _cardUIScene = cardUIScene;
            if (_cardUIScene == null) { Clear(); UpdateCount(); return; }

            if (BatchBacks) { DrawBacks(count); return; }
            var container = _cardContainer ?? this;
            if (!BacksConsistentWithContainer(container)) { Initialize(count, _cardUIScene); return; }

            while (_backs.Count > count)
            {
                var last = _backs[_backs.Count - 1];
                _backs.RemoveAt(_backs.Count - 1);
                if (last == null || !GodotObject.IsInstanceValid(last)) continue;
                if (last.GetParent() == container) container.RemoveChild(last);
                last.QueueFree();
            }
            while (_backs.Count < count) _backs.Add(CreateBack(_backs.Count));

            Relayout();
            UpdateCount();
        }

        /// <summary>容器里的 `CardUI` 子节点数是否恰好等于本组件记录的卡背数（否则说明被别人动过）。</summary>
        private bool BacksConsistentWithContainer(Control container)
        {
            int n = 0;
            foreach (Node child in container.GetChildren())
                if (child is CardUI c && GodotObject.IsInstanceValid(c)) n++;
            return n == _backs.Count;
        }

        /// <summary>新建一张卡背节点（`Initialize` 与 `AdjustTo` 共用，保证两条路径的形态**完全一致**）。</summary>
        private CardUI CreateBack(int index)
        {
            var container = _cardContainer ?? this;
            var ui = CardUI.CreateDeckBack();
            container.AddChild(ui);
            // 【FIX07·2026-11-14 用户实测"LC001 在场时悬浮牌库看不了顶牌"】**卡背必须让开鼠标命中**。
            // 断点实测（`--only=GuiInputSmoke` 的 `[GUI FIX07-DIAG]`）：鼠标移到牌库面板中心时，
            // `Viewport.GuiGetHoveredControl()` 命中的是**这一摞卡背里的 `CardUI`**，不是本面板 ——
            // Godot 的 `mouse_entered` 只发给"最上面那个接收鼠标的控件"（`Pass` 也算接收），
            // **不会向上冒泡给父节点** ⇒ `OnlineDeckZone.MouseEntered` 永不触发 ⇒ `TopPeekProvider`
            // 挂上了也没人调（表现＝授权、快照、委托全对，悬浮就是没反应）。
            // 卡背是纯装饰（恒背面、`CanDrag=false`、`ProcessMode=Disabled`），
            // 本来就不该参与命中；改成 `Ignore` 后命中链自然落到本面板。
            // ⚠ 不要改成给面板加"透明挡板"：那会盖住别处的点击（本面板 `MouseFilter=Pass` 的初衷）。
            ui.MouseFilter = MouseFilterEnum.Ignore;
            ui.AnchorLeft = 0; ui.AnchorRight = 0; ui.AnchorTop = 0; ui.AnchorBottom = 0;
            ui.CustomMinimumSize = new Vector2(CARD_WIDTH, CARD_HEIGHT);
            ui.Size = new Vector2(CARD_WIDTH, CARD_HEIGHT);
            ui.ZIndex = index;            // 真实位置由 Relayout 统一给（错位步长依赖总数）
            return ui;
        }

        /// <summary>按当前张数重排全部卡背的错位与层序（错位步长依赖总数，不能用旧的）。</summary>
        private void Relayout()
        {
            int count = _backs.Count;
            float step = CardLayoutHelper.PileStep(count, PILE_OFFSET, PILE_MAX_SHIFT);
            for (int i = 0; i < count; i++)
            {
                var ui = _backs[i];
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                ui.Position = new Vector2(i * step, i * step);   // 轻微错位叠放（右下，与单机 DeckZone 统一）
                ui.ZIndex = i;
            }
        }

        /// <summary>兼容单机 DeckZone.Initialize 的签名：联机只关心数量，实例内容一律不显示。</summary>
        public void Initialize(List<CardInstance> deckInstances, PackedScene cardUIScene, int playerId = 1)
            => Initialize(deckInstances?.Count ?? 0, cardUIScene);

        private void UpdateCount()
        {
            if (_countLabel != null && GodotObject.IsInstanceValid(_countLabel))
            {
                // 【2026-10-20·用户口径】与单机同口径：封/附风格 + 绝对层（"卡组×30"）
                CardBadgeStyle.ApplyZoneCountLabel(_countLabel);
                _countLabel.Text = $"卡组×{Count}";
            }
        }
    }
}
