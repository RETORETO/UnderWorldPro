using System;
using System.Collections.Generic;
using Godot;

namespace Script.UI.Pm
{
    /// <summary>
    /// 【PM 面板·P0 + P1】把 `` ` `` 文本框那套"手敲命令"变成"点选/拖拽 + 实时预览"。
    ///
    /// ── 它与命令层的唯一关系 ─────────────────────────────────────────────
    ///   本类**不认识任何 Manager**，只做三件事：① 按 schema 生成控件；② 把槽位值拼成一行文本；
    ///   ③ 通过 <see cref="ExecuteRequested"/> 交给 `ArenaOl.SendPMBatch`（→ `DebugCommand` 意图
    ///   → 服务端 `PMCommandManager.TryExecuteCommand`）。
    ///   所以：命令语义、权限、日志、测试契约全部不变；面板坏了最多是"点不出命令"，不会产生非法状态。
    ///
    /// ── 版式（2026-11-13 用户四条口径）──────────────────────────────────
    ///   · **两列**：960 宽，指令卡按"当前较矮的那列"依次摆放（贪心均衡，不按序号劈半，
    ///     否则左列全是高卡、右列全是矮卡，滚动条会一直空一半）；
    ///   · **一行一个「执行」按钮，按钮在行首**：`[执行] 玩家[▾] 数量[− 10 +]`；
    ///   · **有分支就两行、两个按钮**：`draw` = 抽牌行 / 找牌行，各自独立执行（见 `PmAction`）；
    ///   · 只有 `move` 例外：4 个控件装不进一行，第二行不带按钮、缩进对齐到参数位。
    ///
    /// ── 三态（形态设计的关键）────────────────────────────────────────────
    ///   · 收起：右侧竖条，不挡战场（默认态，也是拥挤问题的真正解法）；
    ///   · 展开：960×760 停靠窗，标题条可拖动，位置/收起态持久化到 `user://pm_pad.cfg`；
    ///   · 让位：<see cref="SetArmed"/> 为真时**整窗收起成竖条** + 顶部横幅 + 战场目标描金
    ///     ⇒ 拾取时不遮任何卡（这是"额外开一个窗口"做不到的）。
    ///
    /// ── 层级 ───────────────────────────────────────────────────────────
    ///   `Layers.PmPad`(910) / `PmPadBanner`(912)；两者都在 `Layers.CommandInput`(900) 之上、
    ///   在拖拽残影(918)之下。**禁止写字面量层号**。
    /// </summary>
    public partial class PmPad : Control
    {
        private const string CfgPath = "user://pm_pad.cfg";
        private const float PadWidth = 960f;    // 两列（原来是 480 单列）
        private const float PadHeight = 760f;
        private const float RightGap = MatchHistoryDrawer.EntryEdge + MatchHistoryDrawer.EntryWidth + MatchHistoryDrawer.EntryGap;
        private const float TopGap = 64f;
        /// <summary>行首「执行」按钮宽度：所有行都按这个宽度留位，第二行才能精确缩进对齐。</summary>
        private const float RowButtonWidth = 58f;
        private const float RowSeparation = 6f;
        /// <summary>下拉框的固定宽度（够放下"争夺区 10"/"牌库底"，放不下就走裁剪）。</summary>
        private const float DropdownWidth = 110f;

        // ==================== 对外事件 ====================
        /// <summary>用户点了某行的「执行」或底部「执行预览」——参数是**已拼好的整行命令**。</summary>
        public Action<string> ExecuteRequested;
        /// <summary>用户点了某个卡槽的「选卡 / 选地区」——参数 (槽位全名, 槽位类型)。</summary>
        public Action<string, PmSlotKind> PickRequested;
        /// <summary>面板侧请求退出拾取（点「取消」/ 再点一次已武装的槽位）。</summary>
        public Action CancelRequested;

        // ==================== 内部状态 ====================
        private bool _built;
        private bool _collapsed = true;   // 默认收起：面板一进战场就铺满右侧才是"拥挤"的根源
        private bool _armed;
        private int _areaCount;
        private int _defaultPlayer = 1;
        private bool _dragging;

        /// <summary>
        /// 【2026-11-29 用户口径】「找牌」行卡号槽的默认值＝**卡组内第一张卡的模板编号**（如 `JC001`）。
        ///
        /// 来源由 `ArenaOl` 决定（快照能看到牌库顶就用真顶牌，看不到就用本场卡组文件的第一个条目），
        /// 面板只负责"填进去、且不覆盖用户改过的内容"。
        /// </summary>
        private string _deckCodeDefault;
        /// <summary>上一次由面板**自动**写进卡号槽的文本：只有当前文本仍等于它（或为空）才允许再次覆盖。</summary>
        private string _deckCodeApplied;

        /// <summary>「找牌」卡号槽的全名（`draw` 是多分支命令 ⇒ 键要带分支名）。</summary>
        private const string DeckTakeCodeKey = "draw/take/code";

        private Vector2 _dragStartMouse;
        private Vector2 _dragStartOffsets;

        private const int MaxHistory = 50;
        private readonly List<string> _history = new List<string>();
        private readonly Dictionary<string, SlotRow> _rows = new Dictionary<string, SlotRow>();

        // ==================== 控件 ====================
        private Panel _body;
        private Button _strip;
        private Panel _banner;
        private Label _bannerLabel;
        private HBoxContainer _specColumns;
        private readonly VBoxContainer[] _columns = new VBoxContainer[2];
        private VBoxContainer _historyList;
        private ScrollContainer _specScroll;
        private ScrollContainer _historyScroll;
        private LineEdit _preview;
        private Label _receipt;
        private Button _tabSpec;
        private Button _tabHistory;

        private StyleBoxFlat _cardBox;
        private StyleBoxFlat _cardBoxArmed;
        private StyleBoxFlat _lineNormal;
        private StyleBoxFlat _lineArmed;

        /// <summary>面板是否处于"展开"状态（收起态=false）。</summary>
        public bool IsOpen => _built ? !_collapsed : false;
        internal event Action Opening;

        /// <summary>底部"将执行"行的当前文本（只读，供测试断言拼装结果）。</summary>
        public string PreviewText => _preview?.Text;

        /// <summary>
        /// 【测试观测口】某个槽位的输入框（无该槽 / 该槽不是文本框 ⇒ null）。
        ///
        /// 只给测试用：默认值是否真的填进了控件、回车是否真的接了执行，都只能问控件本身
        /// （headless 无法合成"键盘焦点在框内"这件事，但可以直接 emit `TextSubmitted`）。
        /// </summary>
        internal LineEdit LineEditOf(string fullKey)
        {
            EnsureSpecs();
            if (fullKey == null || !_rows.TryGetValue(fullKey, out var entry)) return null;
            return entry.Line;
        }

        /// <summary>测试观测口：取某行下拉框（步骤 / 地区 / 移动目标）。不存在则 null。</summary>
        internal OptionButton OptionOf(string fullKey)
        {
            EnsureSpecs();
            if (fullKey == null || !_rows.TryGetValue(fullKey, out var entry)) return null;
            return entry.Option;
        }

        /// <summary>指令卡分了几列（版式契约：两列）。</summary>
        public int ColumnCount => _columns.Length;

        /// <summary>某列挂了几张指令卡（含分组小标题以外的卡片；测试用来断言"两列都真的有内容"）。</summary>
        public int SpecCountInColumn(int index)
        {
            EnsureSpecs();
            if (index < 0 || index >= _columns.Length || _columns[index] == null) return 0;
            int n = 0;
            foreach (Node child in _columns[index].GetChildren())
                if (child is PanelContainer) n++;
            return n;
        }

        // ============================================================
        // 构建
        // ============================================================

        public override void _Ready() => EnsureBuilt();

        private void EnsureBuilt()
        {
            if (_built) return;
            _built = true;

            Name = "PmPad";
            MouseFilter = MouseFilterEnum.Ignore;   // 根节点全屏但**不吃事件**（否则整块战场都点不动）
            ZIndex = Layers.PmPad;
            ZAsRelative = false;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            _cardBox = Box(new Color(0.10f, 0.11f, 0.14f, 0.92f), UITheme.Border, 6, 8);
            _cardBoxArmed = Box(new Color(0.16f, 0.14f, 0.08f, 0.95f), UITheme.GoldBright, 6, 8);
            // 与 `UITheme.ApplyLineEdit` 的 ButtonBox 参数**逐项一致**（圆角 6 / 内边距 8）：
            // 否则"描过一次金再取消"之后，输入框会跟没碰过的长得不一样（看起来像被禁用了）。
            _lineNormal = Box(UITheme.Panel, UITheme.Border, 6, 8);
            _lineArmed = Box(new Color(0.20f, 0.17f, 0.08f, 1f), UITheme.Gold, 6, 8);

            BuildBody();
            BuildStrip();
            BuildBanner();
            UpdateVisibility();
        }

        // 面板内只使用固定配色，点选高亮通过替换样式切换。
        private static readonly Dictionary<(Color, Color, int, float), StyleBoxFlat> Boxes = new();

        private static StyleBoxFlat Box(Color bg, Color border, int radius, float margin)
        {
            var key = (bg, border, radius, margin);
            if (Boxes.TryGetValue(key, out var box) && GodotObject.IsInstanceValid(box)) return box;
            var sb = new StyleBoxFlat { BgColor = bg, BorderColor = border };
            sb.SetBorderWidthAll(1);
            sb.SetCornerRadiusAll(radius);
            sb.SetContentMarginAll(margin);
            Boxes[key] = sb;
            return sb;
        }

        private void BuildBody()
        {
            _body = new Panel { Name = "Body", MouseFilter = MouseFilterEnum.Stop };
            _body.AnchorLeft = 1f;
            _body.AnchorRight = 1f;
            _body.OffsetLeft = -PadWidth - RightGap;
            _body.OffsetRight = -RightGap;
            _body.OffsetTop = TopGap;
            _body.OffsetBottom = TopGap + PadHeight;
            // 【2026-11-07·用户口径】"增加 pm 命令面板透明度"：底色不透明度再降一档（0.95 → 0.78），
            // 展开时能看见下面的战场、不挡判断。圆角/内边距与 `UITheme.PanelBox` **逐项一致**（8 / 12），
            // 否则面板会比周围所有面板小一圈。内部指令卡槽与输入框仍保持不透明（可读性优先）。
            UITheme.ApplyPanel(_body, opacity: 0.78f);
            AddChild(_body);

            // ---- 标题条（可拖动）----
            var titleBar = new Panel { Name = "TitleBar", MouseFilter = MouseFilterEnum.Stop };
            titleBar.AnchorLeft = 0f;
            titleBar.AnchorRight = 1f;
            titleBar.AnchorTop = 0f;
            titleBar.OffsetBottom = 36f;
            titleBar.AddThemeStyleboxOverride("panel", Box(UITheme.Panel, UITheme.Border, 6, 4));
            titleBar.GuiInput += OnTitleGuiInput;
            _body.AddChild(titleBar);

            var title = new Label { Text = "PM 面板", Position = new Vector2(10f, 7f) };
            UITheme.ApplyTitle(title, 18);
            titleBar.AddChild(title);

            var hint = new Label { Text = "F3 开关 · 拖动标题条可移 · 每行左侧按钮只执行本行", Position = new Vector2(110f, 10f) };
            hint.AddThemeColorOverride("font_color", UITheme.Disabled);
            hint.AddThemeFontSizeOverride("font_size", 12);
            titleBar.AddChild(hint);

            var collapseBtn = SmallButton("收起", 52f);
            collapseBtn.AnchorLeft = 1f;
            collapseBtn.AnchorRight = 1f;
            collapseBtn.OffsetLeft = -60f;
            collapseBtn.OffsetRight = -8f;
            collapseBtn.OffsetTop = 5f;
            collapseBtn.OffsetBottom = 31f;
            collapseBtn.Pressed += () => SetCollapsed(true);
            titleBar.AddChild(collapseBtn);

            // ---- 页签 ----
            _tabSpec = SmallButton("指令", 90f);
            _tabSpec.Position = new Vector2(8f, 42f);
            _tabSpec.Pressed += () => ShowTab(true);
            _body.AddChild(_tabSpec);

            _tabHistory = SmallButton("历史", 90f);
            _tabHistory.Position = new Vector2(104f, 42f);
            _tabHistory.Pressed += () => ShowTab(false);
            _body.AddChild(_tabHistory);

            // ---- 指令列表（两列）----
            _specScroll = new ScrollContainer { Name = "SpecScroll" };
            _specScroll.AnchorLeft = 0f;
            _specScroll.AnchorRight = 1f;
            _specScroll.AnchorTop = 0f;
            _specScroll.AnchorBottom = 1f;
            _specScroll.OffsetLeft = 8f;
            _specScroll.OffsetRight = -8f;
            _specScroll.OffsetTop = 76f;
            _specScroll.OffsetBottom = -126f;
            _specScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
            _body.AddChild(_specScroll);

            _specColumns = new HBoxContainer { Name = "SpecColumns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _specColumns.AddThemeConstantOverride("separation", 8);
            _specScroll.AddChild(_specColumns);

            for (int i = 0; i < _columns.Length; i++)
            {
                var col = new VBoxContainer
                {
                    Name = "Column" + (i + 1),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                };
                col.AddThemeConstantOverride("separation", 8);
                _columns[i] = col;
                _specColumns.AddChild(col);
            }

            // ---- 历史列表 ----
            _historyScroll = new ScrollContainer { Name = "HistoryScroll", Visible = false };
            _historyScroll.AnchorLeft = 0f;
            _historyScroll.AnchorRight = 1f;
            _historyScroll.AnchorTop = 0f;
            _historyScroll.AnchorBottom = 1f;
            _historyScroll.OffsetLeft = 8f;
            _historyScroll.OffsetRight = -8f;
            _historyScroll.OffsetTop = 76f;
            _historyScroll.OffsetBottom = -126f;
            _historyScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
            _body.AddChild(_historyScroll);

            _historyList = new VBoxContainer { Name = "HistoryList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _historyList.AddThemeConstantOverride("separation", 4);
            _historyScroll.AddChild(_historyList);

            BuildFooter();
            ShowTab(true);
        }

        private void BuildFooter()
        {
            var footer = new Panel { Name = "Footer", MouseFilter = MouseFilterEnum.Stop };
            footer.AnchorLeft = 0f;
            footer.AnchorRight = 1f;
            footer.AnchorTop = 1f;
            footer.AnchorBottom = 1f;
            footer.OffsetTop = -120f;
            footer.OffsetBottom = -6f;
            footer.AddThemeStyleboxOverride("panel", Box(new Color(0.14f, 0.15f, 0.19f, 0.95f), UITheme.Border, 6, 6));
            _body.AddChild(footer);

            var cap = new Label { Text = "将执行（可改）", Position = new Vector2(8f, 4f) };
            cap.AddThemeColorOverride("font_color", UITheme.Text);
            cap.AddThemeFontSizeOverride("font_size", 12);
            footer.AddChild(cap);

            _preview = new LineEdit { Name = "Preview", Position = new Vector2(8f, 22f) };
            _preview.AnchorLeft = 0f;
            _preview.AnchorRight = 1f;
            _preview.OffsetLeft = 8f;
            _preview.OffsetRight = -8f;
            _preview.OffsetTop = 22f;
            _preview.OffsetBottom = 52f;
            _preview.PlaceholderText = "点任意一行左侧的『执行』后这里会显示整行命令，也可手改再执行";
            UITheme.ApplyLineEdit(_preview);
            _preview.TextSubmitted += _ => ExecutePreview();
            footer.AddChild(_preview);

            var run = SmallButton("执行", 82f);
            run.OffsetLeft = 8f;
            run.OffsetTop = 58f;
            run.OffsetBottom = 86f;
            UITheme.ApplyPrimaryButton(run);
            run.Pressed += ExecutePreview;
            footer.AddChild(run);

            var copy = SmallButton("复制", 60f);
            copy.OffsetLeft = 96f;
            copy.OffsetTop = 58f;
            copy.OffsetBottom = 86f;
            copy.Pressed += () => CopyToClipboard(_preview?.Text);
            footer.AddChild(copy);

            var clear = SmallButton("清空", 60f);
            clear.OffsetLeft = 162f;
            clear.OffsetTop = 58f;
            clear.OffsetBottom = 86f;
            clear.Pressed += () =>
            {
                // 【2026-11-20】清空＝回到**默认值**（有默认值的槽位填回默认，其余置空）：
                // 否则清一次之后"抽牌 10 / 建资产 10"就永久丢掉了，用户还得手打回来。
                foreach (var r in _rows.Values) r.Write(r.Slot?.Default ?? "");
                // 【2026-11-29】「找牌」的卡号是**运行期默认值**（不在 schema 的 `Default` 里）⇒ 单独回填，
                // 否则清空后它会变成空格子，与"一打开面板就是有效参数"的口径不一致。
                _deckCodeApplied = null;
                if (_rows.TryGetValue(DeckTakeCodeKey, out var takeRow)) ApplyDeckCodeDefault(takeRow);
                ShowReceipt(true, "已清空所有已填槽位");
            };
            footer.AddChild(clear);

            _receipt = new Label { Name = "Receipt", AutowrapMode = TextServer.AutowrapMode.WordSmart };
            _receipt.AnchorLeft = 0f;
            _receipt.AnchorRight = 1f;
            _receipt.OffsetLeft = 8f;
            _receipt.OffsetRight = -8f;
            _receipt.OffsetTop = 88f;
            _receipt.OffsetBottom = 114f;
            _receipt.AddThemeFontSizeOverride("font_size", 12);
            _receipt.AddThemeColorOverride("font_color", UITheme.Text);
            footer.AddChild(_receipt);
        }

        private void BuildStrip()
        {
            _strip = new Button { Name = "Strip", Text = "PM 面板", Visible = false, MouseForcePassScrollEvents = false, FocusMode = FocusModeEnum.None };
            _strip.AnchorLeft = 1f;
            _strip.AnchorRight = 1f;
            _strip.OffsetLeft = -MatchHistoryDrawer.EntryEdge - MatchHistoryDrawer.EntryWidth;
            _strip.OffsetRight = -MatchHistoryDrawer.EntryEdge;
            _strip.OffsetTop = MatchHistoryDrawer.EntryTop + MatchHistoryDrawer.EntryHeight + MatchHistoryDrawer.EntryGap;
            _strip.OffsetBottom = _strip.OffsetTop + MatchHistoryDrawer.EntryHeight;
            UITheme.ApplySecondaryButton(_strip, shellFeedback: true);
            _strip.Pressed += () => { if (_armed) CancelRequested?.Invoke(); else Toggle(); };
            AddChild(_strip);
        }

        private void BuildBanner()
        {
            _banner = new Panel
            {
                Name = "Banner",
                Visible = false,
                MouseFilter = MouseFilterEnum.Ignore,
                ZIndex = Layers.PmPadBanner,
                ZAsRelative = false,
            };
            _banner.AnchorLeft = 0.5f;
            _banner.AnchorRight = 0.5f;
            _banner.OffsetLeft = -240f;
            _banner.OffsetRight = 240f;
            _banner.OffsetTop = 10f;
            _banner.OffsetBottom = 46f;
            _banner.AddThemeStyleboxOverride("panel",
                Box(new Color(0.18f, 0.15f, 0.05f, 0.96f), UITheme.GoldBright, 8, 6));
            AddChild(_banner);

            _bannerLabel = new Label
            {
                // 【2026-11-14】拾取口径扩了：除了场上高亮目标，展开的浮窗（附属/封印/墓地/资产）与
                // 卡组（＝顶牌）也能点。横幅是玩家在让位态下唯一的提示，不写全就会以为只能点场上；
                // 又因为横幅定宽 480、字体 16，文案必须压到 ~22 个汉字以内（超了会被裁掉尾巴）；
                // 符号一律用工程里已有的（`（` `）` `·` `/`），新字形会让 `FontSubsetTests` 变红。
                // 【2026-11-30】文案随**槽位种类**变（见 `BannerTextFor`）：选地区/选卡或地区时
                // 不写清楚范围，玩家会以为"点地区没反应"。
                Text = BannerTextFor(PmSlotKind.Card),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _bannerLabel.AnchorLeft = 0f;
            _bannerLabel.AnchorRight = 1f;
            _bannerLabel.AnchorTop = 0f;
            _bannerLabel.AnchorBottom = 1f;
            UITheme.ApplyTitle(_bannerLabel, 16);
            _banner.AddChild(_bannerLabel);
        }

        // ============================================================
        // 指令卡（两列）
        // ============================================================

        // Keep the collapsed strip cheap. Defaults may change before the first open.
        internal bool SpecsBuilt { get; private set; }
        private void EnsureSpecs()
        {
            EnsureBuilt();
            if (SpecsBuilt) return;
            SpecsBuilt = true;
            // Preserve the original selection (move defaults to hand before areas exist).
            int areas = _areaCount;
            _areaCount = 0;
            RebuildSpecList();
            if (areas > 0) SetAreaCount(areas);
        }

        private void RebuildSpecList()
        {
            if (_specColumns == null) return;
            foreach (var col in _columns)
            {
                if (col == null) continue;
                foreach (Node child in col.GetChildren())
                {
                    col.RemoveChild(child);   // `QueueFree` 只排队到帧末：同帧内 `GetChildren` 仍会数到它
                    child.QueueFree();
                }
            }
            _rows.Clear();

            // 【分列口径】按**分组**整块分配（贪心：累计高度过半就换列），不按单张卡的序号也不按高度交替：
            //  · 按序号劈半 ⇒ 两列高度差一大截（`move` 两行、`reset` 一行）；
            //  · 按高度交替 ⇒ 同一个分组的卡被劈到两列，两列顶部各挂一条一模一样的分组标题（实测像 bug）。
            // 整组分配后每列都是"分组从上到下"，标题只出现一次。
            var groupOrder = new List<string>();
            var groupSpecs = new Dictionary<string, List<PmSpec>>();
            foreach (var spec in PmPadSpecs.All)
            {
                if (!groupSpecs.TryGetValue(spec.Group, out var bucket))
                {
                    bucket = new List<PmSpec>();
                    groupSpecs[spec.Group] = bucket;
                    groupOrder.Add(spec.Group);
                }
                bucket.Add(spec);
            }

            int totalHeight = 0;
            foreach (var g in groupOrder) totalHeight += GroupHeight(groupSpecs[g]);

            int column = 0;
            int usedHeight = 0;
            foreach (var g in groupOrder)
            {
                int h = GroupHeight(groupSpecs[g]);
                // 换列判据：本组放进去会让上半部分明显超过一半 ⇒ 换列（整组一起走，不切组）
                if (column == 0 && usedHeight > 0 && usedHeight + h / 2 > totalHeight / 2)
                {
                    column = 1;
                    usedHeight = 0;
                }

                var header = new Label { Text = "— " + g + " —" };
                UITheme.ApplyTitle(header, 14);
                _columns[column].AddChild(header);

                foreach (var spec in groupSpecs[g])
                    _columns[column].AddChild(BuildSpecCard(spec));

                usedHeight += h;
            }
        }

        private static int GroupHeight(List<PmSpec> specs)
        {
            int h = 26;   // 分组标题
            foreach (var spec in specs) h += EstimateCardHeight(spec);
            return h;
        }

        /// <summary>卡片高度估算（只用于分列均衡，不参与布局）：标题 34 + 每行 32 + 帮助 18。</summary>
        private static int EstimateCardHeight(PmSpec spec)
        {
            int lines = spec.RowCount;
            if (lines < 1) lines = 1;
            return 34 + lines * 32 + (string.IsNullOrEmpty(spec.Help) ? 0 : 18);
        }

        private Control BuildSpecCard(PmSpec spec)
        {
            // 【必须是 PanelContainer】普通 `Panel` 是 Control、**不会随子节点撑高** ⇒ 指令卡会全部
            // 叠在同一个 y 上（实测截图：文字糊成一片）。`PanelContainer` 只有一个子节点时安全
            // （记忆里的坑是"塞三个子控件标题被吞"，这里只塞一个 VBox）。
            var card = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
            UITheme.ApplyPanel(card);

            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", 4);
            card.AddChild(box);

            // ---- 标题行（只有命令名与中文说明，**不放按钮**）----
            var head = new HBoxContainer();
            box.AddChild(head);

            var name = new Label { Text = spec.Cmd };
            UITheme.ApplyTitle(name, 15);
            head.AddChild(name);

            if (!string.IsNullOrEmpty(spec.Title))
            {
                var title = new Label { Text = "　" + spec.Title };
                UITheme.ApplyBody(title);
                title.AddThemeFontSizeOverride("font_size", 13);
                head.AddChild(title);
            }

            // ---- 分支行：一行一个「执行」按钮，按钮在行首 ----
            foreach (var action in spec.Actions)
            {
                var block = new VBoxContainer();
                block.AddThemeConstantOverride("separation", 3);
                box.AddChild(block);

                int rowCount = action.RowCount;
                for (int r = 0; r < rowCount; r++)
                {
                    var row = new HBoxContainer();
                    row.AddThemeConstantOverride("separation", (int)RowSeparation);
                    block.AddChild(row);

                    if (r == 0)
                    {
                        var run = SmallButton("执行", RowButtonWidth);
                        if (spec.Danger || action.Danger) StyleDanger(run);
                        else UITheme.ApplyPrimaryButton(run);
                        run.Pressed += () => ExecuteAction(spec, action);
                        row.AddChild(run);

                        // 多分支时必须标出"这一行干什么"，否则两个「执行」长得一模一样
                        if (spec.IsBranch && !string.IsNullOrEmpty(action.Label))
                        {
                            var tag = new Label { Text = action.Label, SizeFlagsVertical = SizeFlags.ShrinkCenter };
                            UITheme.ApplyBody(tag);
                            tag.AddThemeColorOverride("font_color", UITheme.Gold);
                            tag.AddThemeFontSizeOverride("font_size", 12);
                            row.AddChild(tag);
                        }
                    }
                    else
                    {
                        // 第二行缩进到参数位（留出按钮 + 分隔的宽度），视觉上属于同一行
                        row.AddChild(new Control { CustomMinimumSize = new Vector2(RowButtonWidth + RowSeparation, 0f) });
                    }

                    foreach (var slot in action.Slots)
                        if (slot.Row == r) AddSlotControl(row, spec, action, slot, card);

                    // 无参命令：整行只有「执行」看着太空 ⇒ 把帮助文案贴在按钮右侧
                    if (action.Slots.Length == 0 && r == 0 && !string.IsNullOrEmpty(spec.Help))
                    {
                        var tip = new Label
                        {
                            Text = spec.Help,
                            SizeFlagsHorizontal = SizeFlags.ExpandFill,
                            SizeFlagsVertical = SizeFlags.ShrinkCenter,
                            ClipText = true,          // 有 ExpandFill 兜底宽度，不会像固定宽标签那样被压成一条缝
                            TooltipText = spec.Help,  // 裁掉的部分悬停可见
                        };
                        tip.AddThemeColorOverride("font_color", UITheme.Disabled);
                        tip.AddThemeFontSizeOverride("font_size", 11);
                        row.AddChild(tip);
                    }
                }
            }

            // 有参卡片的帮助文案统一放卡片底部一行（无参卡已贴在按钮右侧，不重复）
            if (spec.HasSlots && !string.IsNullOrEmpty(spec.Help))
            {
                var help = new Label { Text = spec.Help, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                help.AddThemeColorOverride("font_color", UITheme.Disabled);
                help.AddThemeFontSizeOverride("font_size", 11);
                box.AddChild(help);
            }

            return card;
        }

        private void AddSlotControl(HBoxContainer row, PmSpec spec, PmAction action, PmSlot slot, Control card)
        {
            // 标签用**自然宽度**（不写死像素）：一行要塞 2~3 组参数时，固定宽度会把下拉框挤成一条。
            // ⚠ 不能开 `ClipText`——开了以后 Label 的最小宽度会变成 0，在 HBox 里会被直接压成一条缝
            // （实测：整行只剩"玩家1 下拉 + 数字框"，"玩家"/"数量"两个字完全消失）。
            var label = new Label
            {
                Text = slot.Label,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            UITheme.ApplyBody(label);
            // 可选槽不写"?"（会被读成疑问句）：用**更暗的字色**表示"可留空"，留空的含义交给 placeholder/帮助行
            if (slot.Optional) label.AddThemeColorOverride("font_color", UITheme.Disabled);
            label.AddThemeFontSizeOverride("font_size", 12);
            row.AddChild(label);

            var entry = new SlotRow { Spec = spec, Action = action, Slot = slot, Card = card };
            string key = entry.Key;
            _rows[key] = entry;

            switch (slot.Kind)
            {
                case PmSlotKind.Player:
                {
                    var opt = new OptionButton();
                    opt.AddItem("玩家1", 1);
                    opt.AddItem("玩家2", 2);
                    opt.Selected = _defaultPlayer - 1;
                    opt.ItemSelected += _ => OnRowChanged(entry);
                    StyleOption(opt);
                    // 一行里常与数字框同行：给个不撑爆的最小宽度，剩余空间交给可伸缩的输入框
                    opt.CustomMinimumSize = new Vector2(72f, 0f);
                    opt.SizeFlagsHorizontal = SizeFlags.Fill;
                    opt.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                    row.AddChild(opt);
                    entry.Read = () => opt.GetSelectedId() == 2 ? "2" : "1";
                    entry.Write = v => opt.Selected = v == "2" ? 1 : 0;
                    break;
                }

                case PmSlotKind.Step:
                case PmSlotKind.Enum:
                {
                    var opt = new OptionButton();
                    StyleOption(opt);
                    // **不给 ExpandFill**：下拉框会把整行剩余宽度全部吃掉，同行后面的"目标玩家"就被挤出卡片
                    // （实测 move 第二行右侧被裁）。固定一个够放下"争夺区 10"的宽度，剩余空间留给输入框。
                    opt.CustomMinimumSize = new Vector2(110f, 0f);
                    opt.ClipText = true;   // 只影响绘制；最小宽度还得靠 FitWidth 收口
                    opt.SizeFlagsHorizontal = SizeFlags.Fill;
                    opt.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                    entry.Option = opt;
                    entry.OptionValues = new List<string>();
                    entry.OptionLabels = new List<string>();
                    if (slot.AreaAware) FillMoveTargets(entry);
                    else if (slot.Values != null)
                    {
                        for (int i = 0; i < slot.Values.Length; i++)
                        {
                            string text = slot.Labels != null && i < slot.Labels.Length ? slot.Labels[i] : slot.Values[i];
                            entry.OptionValues.Add(slot.Values[i]);
                            entry.OptionLabels.Add(text);
                            opt.AddItem(text, i);
                        }
                        SelectOptionDefault(opt, entry, slot);
                    }
                    opt.ItemSelected += _ => OnRowChanged(entry);
                    row.AddChild(FitWidth(opt, DropdownWidth));
                    entry.Read = () =>
                    {
                        int id = opt.GetSelectedId();
                        return id >= 0 && id < entry.OptionValues.Count ? entry.OptionValues[id] : null;
                    };
                    entry.Write = v =>
                    {
                        int idx = entry.OptionValues.IndexOf(v);
                        if (idx >= 0) opt.Selected = idx;
                    };
                    break;
                }

                case PmSlotKind.Area:
                {
                    var opt = new OptionButton();
                    StyleOption(opt);
                    // **不给 ExpandFill**：下拉框会把整行剩余宽度全部吃掉，同行后面的"目标玩家"就被挤出卡片
                    // （实测 move 第二行右侧被裁）。固定一个够放下"争夺区 10"的宽度，剩余空间留给输入框。
                    opt.CustomMinimumSize = new Vector2(110f, 0f);
                    opt.ClipText = true;   // 只影响绘制；最小宽度还得靠 FitWidth 收口
                    opt.SizeFlagsHorizontal = SizeFlags.Fill;
                    opt.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                    entry.Option = opt;
                    entry.OptionValues = new List<string>();
                    entry.OptionLabels = new List<string>();
                    FillAreaOptions(entry, _areaCount);
                    opt.ItemSelected += _ => OnRowChanged(entry);
                    row.AddChild(FitWidth(opt, DropdownWidth));
                    entry.Read = () =>
                    {
                        int id = opt.GetSelectedId();
                        return id >= 0 && id < entry.OptionValues.Count ? entry.OptionValues[id] : null;
                    };
                    entry.Write = v =>
                    {
                        int idx = entry.OptionValues.IndexOf(v);
                        if (idx >= 0) opt.Selected = idx;
                    };

                    var pickArea = SmallButton("点选", 46f);
                    pickArea.Pressed += () => RequestPick(entry);
                    row.AddChild(pickArea);
                    break;
                }

                case PmSlotKind.Count:
                {
                    // 整组塞进一个 ShrinkBegin 的 HBox：否则 `−` / `+` 会跟着行宽一起被拉成两条大灰条。
                    // 尺寸压到 22/50/22：一行经常要放"玩家 + 地区 + 点数"三组，56px 的数字框会把整行顶爆。
                    var group = new HBoxContainer
                    {
                        SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
                        SizeFlagsVertical = SizeFlags.ShrinkCenter,
                    };
                    group.AddThemeConstantOverride("separation", 3);
                    row.AddChild(group);

                    var minus = new Button { Text = "−", CustomMinimumSize = new Vector2(22f, 26f), FocusMode = FocusModeEnum.None };
                    UITheme.ApplySecondaryButton(minus);
                    group.AddChild(minus);

                    var edit = new LineEdit { CustomMinimumSize = new Vector2(50f, 26f) };
                    UITheme.ApplyLineEdit(edit);
                    edit.Alignment = HorizontalAlignment.Center;
                    edit.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                    if (!string.IsNullOrEmpty(slot.Placeholder)) edit.PlaceholderText = slot.Placeholder;
                    // 【2026-11-20】默认值必须在挂 `TextChanged` **之前**写进去：先挂后写会触发
                    // 一次 `OnRowChanged`，面板一建出来预览就是半成品命令（还没选玩家/卡）。
                    ApplySlotDefault(edit, slot);
                    group.AddChild(edit);
                    entry.Line = edit;

                    var plus = new Button { Text = "+", CustomMinimumSize = new Vector2(22f, 26f), FocusMode = FocusModeEnum.None };
                    UITheme.ApplySecondaryButton(plus);
                    group.AddChild(plus);

                    minus.Pressed += () => Step(edit, -1, slot.Signed);
                    plus.Pressed += () => Step(edit, +1, slot.Signed);
                    edit.TextChanged += _ => OnRowChanged(entry);
                    // 【2026-11-20·用户口径】光标在输入框里按回车＝执行本行（不必再挪鼠标点「执行」）
                    edit.TextSubmitted += _ => ExecuteAction(spec, action);
                    entry.Read = () => edit.Text;
                    entry.Write = v => edit.Text = v ?? "";
                    break;
                }

                case PmSlotKind.Text:
                case PmSlotKind.Code:
                {
                    // `Code` = 卡号（JC015）：**不给「选卡」按钮**——卡号槽服务端要编号，
                    // 点场上卡填的是 `inst_x`，填进去必然被拒，给按钮等于给一个陷阱。
                    var edit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
                    UITheme.ApplyLineEdit(edit);
                    edit.AddThemeConstantOverride("minimum_character_width", 2);
                    edit.PlaceholderText = slot.Placeholder ?? "";
                    ApplySlotDefault(edit, slot);
                    row.AddChild(edit);
                    entry.Line = edit;
                    edit.TextChanged += _ => OnRowChanged(entry);
                    edit.TextSubmitted += _ => ExecuteAction(spec, action);
                    entry.Read = () => edit.Text;
                    entry.Write = v => edit.Text = v ?? "";
                    // 【2026-11-29 用户口径】「找牌」的卡号槽默认填卡组第一张卡的编号（见 SetDeckDefaultCode）。
                    // 必须在挂完事件之后写：程序赋值不发 `TextChanged`，不会抖出一条半成品预览。
                    if (string.Equals(entry.Key, DeckTakeCodeKey, StringComparison.Ordinal))
                        ApplyDeckCodeDefault(entry);
                    break;
                }

                default: // Card / CardOrArea（两者控件完全一致：输入框 + 「选卡」；差别只在拾取时能点哪些东西）
                {
                    var edit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
                    UITheme.ApplyLineEdit(edit);
                    // Godot 的 LineEdit 默认最小宽度＝4 个字符（`minimum_character_width=4`，实测 76.5px）。
                    // 两列版式里一行要塞两个输入框 + 两个按钮，4 字符宽会把整行顶出卡片 ⇒ 压到 2 字符。
                    edit.AddThemeConstantOverride("minimum_character_width", 2);
                    edit.PlaceholderText = slot.Placeholder ?? "UID";   // 占位文字会撑高 LineEdit 最小宽度，两列版式只用短标记
                    ApplySlotDefault(edit, slot);
                    row.AddChild(edit);
                    entry.Line = edit;
                    edit.TextChanged += _ => OnRowChanged(entry);
                    // 【2026-11-20·用户口径】手填 UID 后按回车即可执行（与「执行」按钮同一出口）
                    edit.TextSubmitted += _ => ExecuteAction(spec, action);

                    var pick = SmallButton("选卡", 46f);
                    // 【2026-11-30·用户口径】`CardOrArea` 的目标槽：这颗按钮**卡与地区都能点**
                    // （点地区卡 ⇒ 填 `地区 N`，拼装器据此改写成 attacharea/sealarea）。
                    // 文案仍是「选卡」——它是"从战场上指一个目标"的入口，不是"只能选卡"。
                    if (slot.Kind == PmSlotKind.CardOrArea) pick.TooltipText = "点卡＝该卡；点地区卡/地区槽＝结附（封印）于地区";
                    pick.Pressed += () => RequestPick(entry);
                    row.AddChild(pick);

                    entry.Read = () => edit.Text;
                    entry.Write = v => edit.Text = v ?? "";
                    break;
                }
            }
        }

        /// <summary>
        /// 给控件套一个**定宽裁剪壳**。
        ///
        /// 为什么需要：`OptionButton` 的最小宽度＝**最长候选项的文字宽**（`jumpto` 的
        /// `CombatInvestigation` ⇒ 单这一个控件就要 300+ px），`ClipText` 只管绘制、不减最小宽度。
        /// 两列版式下一行放两个这种下拉必然超出卡片（实测 `jumpto` 把整列顶到 512px、右列内容被裁一半）。
        /// 壳是普通 `Control`（不聚合子节点最小尺寸）+ `ClipContents`，于是宽度就锁在 110。
        /// </summary>
        private static Control FitWidth(Control inner, float width)
        {
            var holder = new Control
            {
                CustomMinimumSize = new Vector2(width, 26f),
                SizeFlagsHorizontal = SizeFlags.Fill,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                ClipContents = true,
            };
            inner.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            holder.AddChild(inner);
            return holder;
        }

        /// <summary>
        /// `−` / `+` 步进：默认**下界 1**（点数/张数/数量在规则上都是正的）。
        ///
        /// 【2026-11-30·用户口径】`slot.Signed` 为真时允许负数，且**跨过 0**
        /// （0 在这些槽上无意义：`placemarker` 的 0 既不是放置也不是扣减，拼装器会直接拒绝）。
        /// 顺序是 `… -2, -1, 1, 2 …`，与"正负是两个方向"的直觉一致；手敲仍可写任意值。
        /// </summary>
        private void Step(LineEdit edit, int delta, bool signed = false)
        {
            if (edit == null) return;
            if (!Script.IO.WebSafeText.TryParseInt(edit.Text, out int cur)) cur = 1;
            if (!signed && cur < 1) cur = 1;

            int next = cur + delta;
            if (signed)
            {
                if (next == 0) next = delta > 0 ? 1 : -1;   // 跨过 0（0 无意义）
                if (next < -99) next = -99;
                if (next > 99) next = 99;
            }
            else if (next < 1) next = 1;
            edit.Text = Script.IO.WebSafeText.Int(next);
        }

        /// <summary>
        /// 【2026-11-20·用户口径】下拉槽位的默认选中项（`PmSlot.Default` 存的是**命令 token**，
        /// 不是显示文案 ⇒ 中文标签与 token 一一对应时也能对上）。
        ///
        /// 目前只有 `jumpto` 用（默认停在「先手行动」= `ActionFirst`）。与 `ApplySlotDefault` 同一时机：
        /// 在 `ItemSelected` 还没挂上时选好，建面板不会顺带刷出一行半成品预览。
        /// </summary>
        private static void SelectOptionDefault(OptionButton opt, SlotRow entry, PmSlot slot)
        {
            if (opt == null || opt.ItemCount <= 0) return;
            opt.Selected = 0;
            if (string.IsNullOrEmpty(slot?.Default) || entry?.OptionValues == null) return;
            int idx = entry.OptionValues.IndexOf(slot.Default);
            if (idx >= 0 && idx < opt.ItemCount) opt.Selected = idx;
        }

        /// <summary>
        /// 【2026-11-20·用户口径】把槽位的默认值写进输入框（`PmSlot.Default`：抽牌/建资产张数＝10、
        /// 伤害/创伤点数＝1；下拉槽走 `SelectOptionDefault`）。
        ///
        /// 为什么不在 `AddSlotControl` 结尾统一 `entry.Write(默认值)`：`Write` 会触发 `TextChanged`
        /// ⇒ `OnRowChanged` 立刻把底部预览改成"draw 1 10"这种还没选玩家的半成品，且会在建面板时
        /// 反复跑布局。这里只在**控件建好、事件还没挂**的空档赋值。
        /// </summary>
        private static void ApplySlotDefault(LineEdit edit, PmSlot slot)
        {
            if (edit == null || slot == null) return;
            if (string.IsNullOrEmpty(slot.Default)) return;
            edit.Text = slot.Default;
        }

        private void FillMoveTargets(SlotRow entry)
        {
            var values = new List<string>();
            var labels = new List<string>();
            PmPadSpecs.BuildMoveTargets(_areaCount, values, labels);
            ApplyOptions(entry, values, labels);
        }

        private void FillAreaOptions(SlotRow entry, int count)
        {
            var values = new List<string>();
            var labels = new List<string>();
            int n = count < 1 ? 0 : count;
            for (int i = 1; i <= n; i++)
            {
                values.Add(i.ToString());
                labels.Add("地区 " + i);
            }
            // 没有地区槽时给一条占位项：空下拉框看起来像"控件坏了"，而且它会让用户以为能直接点。
            // 值留空 ⇒ 拼装时报「缺地区」，比静默发一条无目标命令好。
            if (n == 0) { values.Add(""); labels.Add("无地区"); }
            ApplyOptions(entry, values, labels);
        }

        private void ApplyOptions(SlotRow entry, List<string> values, List<string> labels)
        {
            var opt = entry.Option;
            if (opt == null) return;
            string keep = entry.Read != null ? entry.Read() : null;

            entry.OptionValues.Clear();
            entry.OptionLabels.Clear();
            opt.Clear();
            for (int i = 0; i < values.Count; i++)
            {
                entry.OptionValues.Add(values[i]);
                entry.OptionLabels.Add(labels[i]);
                opt.AddItem(labels[i], i);
            }
            if (opt.ItemCount == 0) return;

            int idx = keep == null ? 0 : entry.OptionValues.IndexOf(keep);
            opt.Selected = idx < 0 ? 0 : idx;
        }

        private void OnRowChanged(SlotRow entry)
        {
            // 实时预览：只刷"刚被改的那一行"，避免多行半成品互相覆盖。
            // **不在这里报错**——半成品（比如刚打完 inst_ 还没输入数字）是正常过程，错误留给"执行"时报。
            string line = PmPadSpecs.Build(entry.Spec, entry.Action, CollectValues(entry.Spec, entry.Action),
                _defaultPlayer, out _);
            if (line != null && _preview != null) _preview.Text = line;
        }

        /// <summary>
        /// 从**控件当前状态**收集某个分支的槽位值（不另存"影子字典"）：
        /// 存副本就会出现"回填了控件、字典还是旧的"这类双真源漂移。
        /// </summary>
        private Dictionary<string, string> CollectValues(PmSpec spec, PmAction action)
        {
            var dict = new Dictionary<string, string>();
            if (spec == null || action == null) return dict;
            foreach (var entry in _rows.Values)
            {
                if (!ReferenceEquals(entry.Spec, spec)) continue;
                if (!ReferenceEquals(entry.Action, action)) continue;
                string v = entry.Read?.Invoke();
                if (!string.IsNullOrEmpty(v)) dict[entry.Slot.Key] = v;
            }
            return dict;
        }

        // ============================================================
        // 执行
        // ============================================================

        private void ExecuteAction(PmSpec spec, PmAction action)
        {
            string line = PmPadSpecs.Build(spec, action, CollectValues(spec, action), _defaultPlayer, out string error);
            if (line == null)
            {
                ShowReceipt(false, error ?? "参数不完整");
                return;
            }
            _preview.Text = line;
            Run(line);
        }

        /// <summary>
        /// 【2026-11-29 用户口径】设置「找牌」卡号槽的默认值（＝卡组内第一张卡的模板编号，如 `JC001`）。
        ///
        /// 由 `ArenaOl` 在面板建好、每次展开时喂进来（口径见那里的 `ResolvePmDeckCodeDefault`）。
        /// **不覆盖用户手改过的内容**：只有当前文本为空、或仍等于上一次自动填入的值时才写。
        /// 面板还没构建时先把值记下来，等 `EnsureBuilt` 建到那一行时由 `ApplyDeckCodeDefault` 补上。
        /// </summary>
        public void SetDeckDefaultCode(string code)
        {
            string next = string.IsNullOrEmpty(code) ? null : code.Trim();
            if (string.Equals(next, _deckCodeDefault, StringComparison.Ordinal)) return;
            _deckCodeDefault = next;
            if (!_built) return;
            if (_rows.TryGetValue(DeckTakeCodeKey, out var entry)) ApplyDeckCodeDefault(entry);
        }

        /// <summary>把 <see cref="_deckCodeDefault"/> 写进卡号槽（只在"用户没动过"时写，见 SetDeckDefaultCode）。</summary>
        private void ApplyDeckCodeDefault(SlotRow entry)
        {
            if (entry?.Line == null || string.IsNullOrEmpty(_deckCodeDefault)) return;
            string cur = entry.Line.Text ?? "";
            bool untouched = cur.Length == 0 || string.Equals(cur, _deckCodeApplied, StringComparison.Ordinal);
            if (!untouched) return;
            // 程序赋值不发 `TextChanged`（Godot 只在用户输入时发）⇒ 不会抖出一条半成品预览
            entry.Line.Text = _deckCodeDefault;
            _deckCodeApplied = _deckCodeDefault;
        }

        /// <summary>测试观测口：当前「找牌」卡号槽的默认值（未设置为 null）。</summary>
        internal string DeckDefaultCode => _deckCodeDefault;

        /// <summary>把一行命令放进"将执行"（历史条目点击、外部脚本/冒烟探针共用）。</summary>
        public void LoadPreview(string line)
        {
            EnsureBuilt();
            if (_preview == null) return;
            _preview.Text = line ?? "";
        }

        /// <summary>执行"将执行"行里的命令（底部「执行」按钮 / `Enter` / 冒烟探针）。</summary>
        public void ExecutePreview()
        {
            string line = _preview?.Text;
            if (string.IsNullOrWhiteSpace(line)) { ShowReceipt(false, "预览为空：先拼一条命令"); return; }
            Run(line.Trim());
        }

        private void Run(string line)
        {
            if (ExecuteRequested == null) { ShowReceipt(false, "面板未接入对局"); return; }
            ExecuteRequested(line);
        }

        /// <summary>上行后的回执（本地"已上行"，或服务端拒绝原因）。</summary>
        public void ShowReceipt(bool ok, string message)
        {
            EnsureBuilt();
            if (_receipt == null) return;
            _receipt.Text = (ok ? "✔ " : "✘ ") + (message ?? "");
            _receipt.AddThemeColorOverride("font_color", ok ? UITheme.Success : UITheme.Danger);
        }

        // ============================================================
        // 拾取（P1）
        // ============================================================

        private void RequestPick(SlotRow entry)
        {
            if (PickRequested == null) return;
            PickRequested(entry.Key, entry.Slot.Kind);
        }

        /// <summary>战场回填一个槽位（`ArenaOl` 命中目标后调用）。</summary>
        public void FillSlot(string fullKey, string text)
        {
            EnsureSpecs();
            if (fullKey == null || !_rows.TryGetValue(fullKey, out var entry)) return;
            entry.Write?.Invoke(text ?? "");
            OnRowChanged(entry);
            ApplyArmedVisual(fullKey, false);
        }

        /// <summary>武装态视觉：槽位描金（配合战场目标描金 + 顶部横幅＝三重可见性）。</summary>
        public void ApplyArmedVisual(string fullKey, bool on)
        {
            if (!_built || fullKey == null) return;
            EnsureSpecs();
            if (!_rows.TryGetValue(fullKey, out var entry)) return;
            if (entry.Card != null)
                entry.Card.AddThemeStyleboxOverride("panel", on ? _cardBoxArmed : _cardBox);
            if (entry.Line != null)
                entry.Line.AddThemeStyleboxOverride("normal", on ? _lineArmed : _lineNormal);
        }

        /// <summary>进入/退出拾取态：让位（整窗收起成竖条）+ 顶部横幅。</summary>
        public void SetArmed(bool armed)
        {
            EnsureBuilt();
            _armed = armed;
            UpdateVisibility();
        }

        /// <summary>
        /// 武装态的种类（只用来选横幅文案，**不参与任何判定**）。
        /// 判定真源在 `ArenaOl._pmArmedKind`；这里存一份是为了让横幅说人话
        /// （选地区时不能写"场上卡"，选"卡或地区"时两样都得写出来）。
        /// </summary>
        private PmSlotKind _armedKind = PmSlotKind.Card;

        /// <summary>进入拾取态并带上槽位种类（`ArenaOl.OnPmPickRequested` 调这个重载）。</summary>
        public void SetArmed(bool armed, PmSlotKind kind)
        {
            _armedKind = kind;
            if (_bannerLabel != null) _bannerLabel.Text = BannerTextFor(kind);
            SetArmed(armed);
        }

        /// <summary>
        /// 让位态横幅文案（**按槽位种类**）：三种范围各不相同，写全才不会"点地区没反应"。
        /// 定宽 480 / 字体 16 ⇒ 每条都压在 ~22 个汉字内（超了尾巴被裁）。
        /// </summary>
        private static string BannerTextFor(PmSlotKind kind)
        {
            if (kind == PmSlotKind.Area) return "PM 拾取：点地区卡/地区槽 · Esc 取消";
            if (kind == PmSlotKind.CardOrArea) return "PM 拾取：卡或地区（点地区＝结附于此）· Esc 取消";
            return "PM 拾取：场上卡 / 浮窗卡 / 卡组（顶牌）· Esc 取消";
        }

        public void SetCollapsed(bool collapsed)
        {
            EnsureBuilt();
            if (!collapsed) Opening?.Invoke();
            _collapsed = collapsed;
            if (!collapsed) _armed = false;
            UpdateVisibility();
            SaveLayout();
        }

        public void Toggle()
        {
            EnsureBuilt();
            SetCollapsed(!_collapsed);
        }

        private void UpdateVisibility()
        {
            if (_body == null || _strip == null || _banner == null) return;
            if (!_armed && !_collapsed) EnsureSpecs();
            _body.Visible = !_armed && !_collapsed;
            _strip.Visible = true;
            _strip.Text = _armed ? "选卡中 · Esc" : "PM 面板";
            _banner.Visible = _armed;
        }

        /// <summary>点击位置是否落在面板可见区域（`ArenaOl._Input` 用它决定"让给 GUI"还是"面板接管"）。</summary>
        public bool ContainsGlobalPoint(Vector2 globalPos)
        {
            if (!_built) return false;
            if (_body != null && _body.Visible && _body.GetGlobalRect().HasPoint(globalPos)) return true;
            if (_strip != null && _strip.Visible && _strip.GetGlobalRect().HasPoint(globalPos)) return true;
            return false;
        }

        /// <summary>
        /// 【2026-11-11·用户口径】左键按下时，若焦点在面板内某个 <see cref="LineEdit"/> 上、
        /// 而落点**不在该输入框自己的矩形内**，就主动摘掉焦点。
        ///
        /// 为什么需要：Godot 只有"点了另一个 focusable 控件"才会转移焦点。本面板的按钮/下拉
        /// 一律 `FocusMode=None`，战场上的卡/地区槽位更是纯 Control ⇒ 点它们时焦点会一直留在
        /// 刚才那个 LineEdit，实机表现就是「点了场上的卡，光标还在输入框里」。
        /// 由 `ArenaOl.ReleaseCommandInputFocusOnClickOutside` 在每次左键按下时调用；
        /// **只摘焦点、不吞事件**，该次点击照常落到卡牌/按钮上。
        ///
        /// 判据取"落点是否在该输入框矩形内"而不是"是否在面板外"：点面板内的按钮/空白处
        /// 同样会失焦（符合"点击输入框外的位置光标应离开"），点框内则继续编辑。
        /// </summary>
        public void ReleaseLineEditFocusOnClickOutside(Vector2 globalPos)
        {
            // 【双保险】拾取态整窗让位给战场（`SetArmed` 只切可见性、**不改** `_collapsed`）：
            // 此时「点场上卡」是回填槽位，不该让面板输入框失焦断开 IME。
            // `ArenaOl` 调用点已用 `_pmArmedKey == null` 挡过一次，这里再挡一次，
            // 保证面板被单独复用 / 测试时口径也一致。
            if (!_built || _armed) return;
            ReleaseIfOutside(_preview, globalPos);
            foreach (var row in _rows.Values)
                if (row?.Line != null) ReleaseIfOutside(row.Line, globalPos);
        }

        private static void ReleaseIfOutside(LineEdit edit, Vector2 globalPos)
        {
            if (edit == null || !GodotObject.IsInstanceValid(edit) || !edit.HasFocus()) return;
            if (edit.GetGlobalRect().HasPoint(globalPos)) return;   // 点在自己框内：继续编辑
            edit.ReleaseFocus();
        }

        // ============================================================
        // 地区数 / 默认玩家
        // ============================================================

        /// <summary>地区数变化（快照重建后由 `ArenaOl.RebuildAreas` 调用）：重建地区下拉与 `move` 目标下拉。</summary>
        public void SetAreaCount(int count)
        {
            EnsureBuilt();
            _areaCount = count < 0 ? 0 : count;
            foreach (var entry in _rows.Values)
            {
                if (entry.Slot == null) continue;
                if (entry.Slot.Kind == PmSlotKind.Area) FillAreaOptions(entry, _areaCount);
                else if (entry.Slot.Kind == PmSlotKind.Enum && entry.Slot.AreaAware) FillMoveTargets(entry);
            }
        }

        /// <summary>玩家下拉的默认值（跟随当前视角座位）。
        /// 只改"还是旧默认值"的那些行：用户手动选过 P2 的卡不会被切视角冲掉。
        /// `move` 没有玩家槽（服务端要的搜索域玩家由 <see cref="_defaultPlayer"/> 隐式补上）。</summary>
        public void SetDefaultPlayer(int seat)
        {
            EnsureBuilt();
            int next = seat == 2 ? 2 : 1;
            string oldText = _defaultPlayer.ToString();
            string newText = next.ToString();
            foreach (var entry in _rows.Values)
            {
                if (entry.Slot == null || entry.Slot.Kind != PmSlotKind.Player) continue;
                string cur = entry.Read?.Invoke();
                if (string.IsNullOrEmpty(cur) || cur == oldText) entry.Write?.Invoke(newText);
            }
            _defaultPlayer = next;
        }

        // ============================================================
        // 历史
        // ============================================================

        public void PushHistory(string line)
        {
            EnsureBuilt();
            if (string.IsNullOrWhiteSpace(line)) return;
            _history.Insert(0, line.Trim());
            while (_history.Count > MaxHistory) _history.RemoveAt(_history.Count - 1);
            RebuildHistory();
        }

        private void RebuildHistory()
        {
            if (_historyList == null) return;
            foreach (Node child in _historyList.GetChildren()) child.QueueFree();

            if (_history.Count == 0)
            {
                var empty = new Label { Text = "（还没有执行过命令）" };
                UITheme.ApplyBody(empty);
                _historyList.AddChild(empty);
                return;
            }

            foreach (var line in _history)
            {
                var btn = new Button { Text = line, Alignment = HorizontalAlignment.Left, FocusMode = FocusModeEnum.None };
                UITheme.ApplySecondaryButton(btn);
                btn.Pressed += () =>
                {
                    LoadPreview(line);
                    ShowReceipt(true, "已载入预览，按「执行」发送");
                };
                _historyList.AddChild(btn);
            }
        }

        private void ShowTab(bool specTab)
        {
            if (_specScroll == null || _historyScroll == null) return;
            _specScroll.Visible = specTab;
            _historyScroll.Visible = !specTab;
            if (_tabSpec != null)
            {
                if (specTab) UITheme.ApplyPrimaryButton(_tabSpec);
                else UITheme.ApplySecondaryButton(_tabSpec);
            }
            if (_tabHistory != null)
            {
                if (specTab) UITheme.ApplySecondaryButton(_tabHistory);
                else UITheme.ApplyPrimaryButton(_tabHistory);
            }
            if (!specTab) RebuildHistory();
        }

        // ============================================================
        // 位置持久化 + 拖动
        // ============================================================

        private void OnTitleGuiInput(InputEvent @event)
        {
            if (_body == null) return;
            if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    _dragging = true;
                    _dragStartMouse = GetGlobalMousePosition();
                    _dragStartOffsets = new Vector2(_body.OffsetLeft, _body.OffsetTop);
                }
                else if (_dragging)
                {
                    _dragging = false;
                    SaveLayout();
                }
            }
            else if (@event is InputEventMouseMotion && _dragging)
            {
                var d = GetGlobalMousePosition() - _dragStartMouse;
                float left = _dragStartOffsets.X + d.X;
                float top = _dragStartOffsets.Y + d.Y;
                _body.OffsetLeft = Mathf.Clamp(left, -1700f, -PadWidth - RightGap);
                _body.OffsetRight = _body.OffsetLeft + PadWidth;
                _body.OffsetTop = Mathf.Clamp(top, 0f, 900f);
                _body.OffsetBottom = _body.OffsetTop + PadHeight;
            }
        }

        public void SaveLayout()
        {
            if (_body == null) return;
            var cfg = new ConfigFile();
            cfg.SetValue("pad", "left", _body.OffsetLeft);
            cfg.SetValue("pad", "top", _body.OffsetTop);
            cfg.SetValue("pad", "collapsed", _collapsed);
            cfg.Save(CfgPath);
        }

        public void RestoreLayout()
        {
            EnsureBuilt();
            var cfg = new ConfigFile();
            if (cfg.Load(CfgPath) != Error.Ok) { UpdateVisibility(); return; }
            if (_body != null)
            {
                float left = (float)cfg.GetValue("pad", "left", _body.OffsetLeft);
                float top = (float)cfg.GetValue("pad", "top", _body.OffsetTop);
                _body.OffsetLeft = Mathf.Clamp(left, -1700f, -PadWidth - RightGap);
                _body.OffsetRight = _body.OffsetLeft + PadWidth;
                _body.OffsetTop = Mathf.Clamp(top, 0f, 900f);
                _body.OffsetBottom = _body.OffsetTop + PadHeight;
            }
            _collapsed = (bool)cfg.GetValue("pad", "collapsed", false);
            UpdateVisibility();
        }

        // ============================================================
        // 小工具
        // ============================================================

        private static Button SmallButton(string text, float width)
        {
            var b = new Button
            {
                Text = text,
                CustomMinimumSize = new Vector2(width, 26f),
                // 【2026-11-07·用户反馈】"面板打开后选中过的按钮，按空格会再次执行"——
                // Godot 的按钮点完会保留焦点，空格/回车会再触发一次 `Pressed`。
                // 本面板全是鼠标点选，用不到键盘焦点 ⇒ 一律不吃焦点，空格就回归"什么都不做"。
                FocusMode = FocusModeEnum.None,
            };
            UITheme.ApplySecondaryButton(b);
            return b;
        }

        /// <summary>`OptionButton` 的暗色样式（`UITheme.ApplyLineEdit` 只吃 `LineEdit`，不能套用）。</summary>
        private static void StyleOption(OptionButton opt)
        {
            if (opt == null) return;
            PopupTransition.Track(opt.GetPopup());
            opt.FocusMode = FocusModeEnum.None;   // 同上：不吃焦点，空格不重开下拉
            opt.AddThemeColorOverride("font_color", UITheme.Gold);
            opt.AddThemeColorOverride("font_hover_color", UITheme.GoldBright);
            opt.AddThemeColorOverride("font_pressed_color", UITheme.Gold);
            opt.AddThemeStyleboxOverride("normal", Box(UITheme.Panel, UITheme.Border, 4, 4));
            opt.AddThemeStyleboxOverride("hover", Box(new Color(0.18f, 0.19f, 0.24f, 1f), UITheme.Border, 4, 4));
            opt.AddThemeStyleboxOverride("pressed", Box(new Color(0.15f, 0.16f, 0.20f, 1f), UITheme.Border, 4, 4));
            opt.AddThemeStyleboxOverride("focus", Box(UITheme.Panel, UITheme.Gold, 4, 4));
        }

        private static void StyleDanger(Button b)
        {
            if (b == null) return;
            UITheme.ApplySecondaryButton(b);
            b.AddThemeColorOverride("font_color", UITheme.Danger);
            b.AddThemeColorOverride("font_hover_color", UITheme.Danger);
        }

        private void CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            DisplayServer.ClipboardSet(text);
            ShowReceipt(true, "已复制到剪贴板");
        }

        /// <summary>一张指令卡里的一行槽位（控件 + 读写 + 回填）。</summary>
        private sealed class SlotRow
        {
            public PmSpec Spec;
            public PmAction Action;
            public PmSlot Slot;
            /// <summary>该槽所属的指令卡容器（`PanelContainer`）：描金就描它。</summary>
            public Control Card;
            public LineEdit Line;
            public OptionButton Option;
            public List<string> OptionValues;
            public List<string> OptionLabels;
            public Func<string> Read = () => null;
            public Action<string> Write = _ => { };

            /// <summary>
            /// 槽位全名（`ArenaOl` 拾取武装的标记、以及回填时的查表键）。
            /// 单分支命令仍是 `kill/card`（历史键不变）；多分支命令必须带分支名
            /// （`draw/take/code`），否则两行里的同名字段会互相覆盖。
            /// </summary>
            public string Key => Spec.IsBranch
                ? Spec.Cmd + "/" + Action.Variant + "/" + Slot.Key
                : Spec.Cmd + "/" + Slot.Key;
        }
    }
}
