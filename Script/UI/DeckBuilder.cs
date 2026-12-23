using Godot;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI.Online;
using Script.UI;

public partial class DeckBuilder : Control
{
    private VBoxContainer _poolList;
    private readonly Dictionary<string, Label> _poolCounts = new(System.StringComparer.Ordinal);
    private LineEdit _nameEdit;
    private Label _countLabel;
    /// <summary>【2026-10-17】卡组构成统计条（颜色数量 + 费用数量），显示在底栏。</summary>
    private Label _statsLabel;
    /// <summary>【2026-11-20】颜色统计图标行（图标+张数），与费用文字同处底栏。强制单行不折行。</summary>
    private HBoxContainer _statsColorFlow;
    /// <summary>【2026-11-20】魔法领域合计行（图标+点数合计），跟在颜色行之后，同样强制单行。</summary>
    private HBoxContainer _statsDomainFlow;
    /// <summary>【2026-12-01】费用统计图标行（Cost/ 图标+张数），替掉原「1费12 2费24」文字。</summary>
    private HBoxContainer _statsCostFlow;
    // 【2026-10-17 · 卡组名 + 载入合并】原来"顶部下拉框选卡组"与"底栏输入卡组名"是两处控件；
    // 现在合并为一条「输入框 + 右侧 ▾ 下拉」：选卡组文件即打开并回填卡组名，保存时按卡组名覆盖同名文件。
    private Button _deckLoadButton;
    private PanelContainer _deckLoadPanel;
    private bool _deckLoadOpen;
    private VBoxContainer _deckLoadList;
    /// <summary>卡组清单上方的筛选条（来源 + 颜色）。</summary>
    private VBoxContainer _deckLoadFilterBar;
    private SavedDeckFilters _deckLoadFilters;
    private List<KeyValuePair<DeckCatalog.DeckSource, List<string>>> _deckLoadGroups;
    /// <summary>「删除」按钮（在「保存」左侧）。</summary>
    private Button _deckDeleteButton;
    private Button _deckClearButton;
    /// <summary>当前载入/保存的卡组文件路径（删除按钮的默认目标；没载入任何卡组时为 null）。</summary>
    private string _loadedDeckPath;
    private bool _cloudDeckDeletePending;
    /// <summary>卡组提示/确认弹窗（自绘，支持"点弹窗外关闭"）。</summary>
    private Control _deckModal;
    private LineEdit _searchBox;
    private LineEdit _councilSearch;
    private HBoxContainer _councilFields;
    private OptionButton _councilColor, _councilOrg, _councilPack;
    private bool _playerExpanded, _councilExpanded;
    private Button _prevPage;
    private Button _nextPage;
    private Label _pageLabel;
    // 【筛选模式】卡池搜索对象的切换：卡牌 / 秘社
    private CheckBox _cardModeCheck;
    private CheckBox _councilModeCheck;
    private Control _poolPager;
    /// <summary>true＝秘社模式（卡池展示秘社候选）；false＝卡牌模式（原行为）。</summary>
    private bool _councilMode;
    /// <summary>互斥回调重入保护：程序化设置 ButtonPressed 会再次触发 Toggled。</summary>
    private bool _syncingModeChecks;
    /// <summary>秘社模式下过滤后的候选列表（用于渲染）。</summary>
    private List<string> _councilFilterPaths = new List<string>();

    // 【秘社批次】构筑限制展示与违规校验（"当前 X 张 / 需要 ≥N 张"）
    private VBoxContainer _restrictionBox;
    private Label _restrictionSummary;
    /// <summary>
    /// 秘社限制的**动态行专属容器**（刷新时只清空这里）。
    /// ⚠【2026-10-31 修】原来动态行直接加在 `_restrictionBox` 上、靠"除摘要外全删"清理，
    /// 结果把后来挂进同一容器、**与本面板同级**的 `_copyLimitBox` 一起 QueueFree 掉了 ⇒
    /// 点保存时先刷秘社面板、再刷同名面板就 `ObjectDisposedException: Cannot access a disposed object`.
    /// 现在两个面板各管各的容器，清理互不越界（谁再加子面板也不会被误删）。
    /// </summary>
    private VBoxContainer _restrictionLines;
    // 【同名张数批次 · 2026-10-31】同名限制展示（每名 ≤3 / 唯一 ≤1 / 卡文"数量不限"豁免）
    private VBoxContainer _copyLimitBox;
    private Label _copyLimitSummary;
    /// <summary>同名限制的动态行专属容器（同 `_restrictionLines`，刷新只清这里）。</summary>
    private VBoxContainer _copyLimitLines;

    // ============================================================
    // 【2026-10-17 · 卡组框重做】卡组不再用 VBoxContainer 逐行排列，改成**固定尺寸的列式卡组板**：
    //   DeckPanel（固定锚点 = 卡组框尺寸固定）
    //     ├ InfoPanel   ← 秘社条 + 构筑限制（**框外**，需求 11 保证内容量不减）
    //     ├ SortBar     ← 排序优先级下拉（框外）
    //     ├ DeckScroll  ← 卡组框本体（ScrollContainer，竖向不滚、内建横条隐藏）
    //     │   └ DeckBoard ← 运行期绝对定位所有"同名组"节点
    //     └ DeckHBar    ← 框外底部的横向滑动条（仅内容横向溢出时显示）
    // 列高 = DeckScroll 的可视高度（运行期量取），故列高天然等于"卡组框可视高度"。
    // ============================================================
    private ScrollContainer _deckScroll;
    private Control _deckBoard;
    private HScrollBar _deckHBar;
    private Button _sortModeButton;
    private CardHoverPreview _hoverPreview;
    /// <summary>
    /// 【2026-11-22·用户口径】卡池"左键加入卡组"的飞行动画层：复用游戏内 `CardFlyLayer`
    /// 的 smoothstep + 抬升曲线（不另造一套插值），从列表卡图起飞、落进卡组框。
    /// </summary>
    private CardFlyLayer _addFlyLayer;
    /// <summary>加入卡组的飞行时长（秒）。比游戏内洗回牌库的 0.55 略短：这里只是"入列"提示。</summary>
    private const float AddFlyDuration = 0.45f;

    /// <summary>
    /// 【2026-11-22】卡池/秘社行的"整行悬浮"登记表：行控件 →（锚点卡图, 卡模板）。
    ///
    /// 为什么不用 `MouseEntered/MouseExited`（与 <see cref="UpdateDeckHover"/> 同一条教训）：
    ///   · Godot 只把 hover 发给**最顶层**的可接收控件 —— 鼠标压在缩略图(`Stop`)、`VBoxContainer`(`Pass`)
    ///     或「添加」按钮上时，行本身根本收不到 `MouseEntered`；
    ///   · 反过来，指针从行移到它自己的子控件上，行会收到 `MouseExited`
    ///     ⇒ 一进卡图浮层就闪没（用户报障"整行悬浮完全没有显示"的第二层原因）。
    /// 现在改为每帧拿"鼠标下最顶层控件"向上溯到本表里的行，父子遮挡/按钮/容器一律自然覆盖。
    /// </summary>
    private readonly System.Collections.Generic.Dictionary<Control, RowHoverEntry> _rowHoverAreas = new();
    /// <summary>当前正弹着整行预览的行（null＝没有）。</summary>
    private Control _rowHoverActive;
    /// <summary>
    /// 刚点过"加入"的那张卡（模板路径）与静默截止时刻（`Time.GetTicksMsec()`）：
    /// 加入会重建卡池行，新行下一帧就会被轮询命中并重新弹浮层，正好盖住飞行动画。
    /// 只对**同一张卡**静默（鼠标移到别的行照常弹），指针离开所有行即解除。
    /// </summary>
    private string _rowHoverMutePath;
    private ulong _rowHoverMuteUntilMs;

    /// <summary>一行的悬浮预览入参：锚点（卡图）、卡模板与模板路径（路径用于"刚加入"静默判定）。</summary>
    private readonly struct RowHoverEntry
    {
        public readonly Control Anchor;
        public readonly BaseCardData Data;
        public readonly string Path;
        public RowHoverEntry(Control anchor, BaseCardData data, string path)
        {
            Anchor = anchor;
            Data = data;
            Path = path;
        }
    }
    private DeckBoardLayout.DeckSortMode _sortMode = DeckBoardLayout.DeckSortMode.CostFirst;
    /// <summary>列高（= 卡组框可视高度），首帧后由 <see cref="RecomputeDeckLayout"/> 量取。</summary>
    private float _columnH;
    private bool _boardBuilt;
    /// <summary>外置横滑条 ↔ 内建横滑条 同步时的重入保护。</summary>
    private bool _syncingHBar;
    private int _layoutRetry;
    /// <summary>当前被悬浮的组的节点（null = 没有）。</summary>
    private Control _hoverGroupNode;
    /// <summary>组节点 ↔ 组数据（悬浮命中用；顺序 = 绘制顺序）。</summary>
    private readonly List<(DeckBoardLayout.DeckBoardGroup Group, Control Node)> _groupNodes
        = new List<(DeckBoardLayout.DeckBoardGroup, Control)>();
    /// <summary>模板路径 → 卡模板数据（供悬浮展示，避免每次悬浮都重新 Load）。</summary>
    private readonly Dictionary<string, PlayerCardData> _boardData = new Dictionary<string, PlayerCardData>();
    /// <summary>【2026-12-01 用户口径】当前卡组里不符合构筑规则的模板路径 ⇒ 卡组板整组盖红罩。</summary>
    private readonly HashSet<string> _illegalCardPaths = new HashSet<string>();

    /// <summary>
    /// 卡组板 / 卡池行共用的**缩略图**尺寸。这是"预览尺寸"，与玩法卡真源
    /// （<see cref="CardLayoutHelper.CARD_WIDTH"/> / <see cref="CardLayoutHelper.CARD_HEIGHT"/> = 140×196）
    /// **解耦**，不能直接引用后者。
    ///
    /// 【2026-10-20 修复 · 角标与 ± 偏移的根因】
    /// 原先 `DeckColumnW` 与 `RebuildDeckBoard` 的布局参数都引自 `CARD_WIDTH/CARD_HEIGHT`。
    /// P0（2026-10-18）把玩法卡从 100×140 放大到 140×196 之后：
    ///   · **布局**按 140 宽、196 高算（列宽 150、组高 196 + (n-1)×28）；
    ///   · **缩略图**（`MakeCardThumb`）仍写死 100×140；
    /// 于是画在 `groupH - 22` 的份数角标 `×N` 与画在 `cardW - 46 / -22` 的 `±` 按钮
    /// 全部落到卡片矩形之外 —— 表现为"文字和符号整体偏移"。
    /// `DeckBoardLayout` 的默认参数（100/140/110）与 `DeckBoardLayoutTests` 也都是 100×140，
    /// 说明这套算法本来就是给缩略图设计的，所以这里把尺寸**钉死**成预览尺寸。
    /// 若要改成跟随玩法卡尺寸，必须同时改 `MakeCardThumb`，否则又会错位。
    /// </summary>
    private const float DeckThumbW = 100f;
    private const float DeckThumbH = 140f;

    /// <summary>卡组板：列宽（缩略图宽 + 列间空隙）。</summary>
    private const float DeckColumnW = DeckThumbW + 10f;
    /// <summary>卡组板：初始堆叠错位步长 = 上方卡露出的高度（正好压住卡图顶部标题栏的卡名）。</summary>
    private const float DeckOffset0 = 28f;
    /// <summary>卡组板：异名组之间的纵向空隙（保证异名组不重叠）。</summary>
    private const float DeckGroupGap = 8f;
    /// <summary>卡组板：同名组张数上限（超出部分另起一组）。</summary>
    private const int DeckMaxPerGroup = 50;

    /// <summary>卡组合法所需的最少卡牌张数（不含秘社卡，按份数累计）。不足则视为违规卡组。</summary>
    private const int MinDeckSize = 50;

    // 分页
    /// <summary>
    /// 单页行数（默认值）。**可被命令行开关 `--wp-pagesize=N` 覆盖**（见 Script/Web/WebPerfParams.cs），
    /// 用于不重导出就做「行数 ↔ 耗时是否线性」的性能对照实验（E1）。
    /// 单条结果是带五行数据的信息面板（约 10 个控件 + 5 个 Label），比原先的一张卡图重得多。
    ///
    /// 【B1：40 → 12，2026-10-11】原来 40 行/页：一屏实际只看得到约 5 行（行高≈148px），
    /// 也就是说 35/40 的行是白建的 —— 而每行要建约 10 个控件并参与布局，
    /// 一页合计约 400 个控件。Web（wasm）上这份同步建节点的开销足以把界面卡住十几秒，
    /// 正是「点编辑卡组几乎无法下一步」的主因之一。改成 12（≈2 屏多）后同步成本降到约 30%。
    /// </summary>
    private const int DefaultPageSize = 12;
    private static int PageSize => WebPerfParams.PageSizeOverride > 0 ? WebPerfParams.PageSizeOverride : DefaultPageSize;
    private int _poolPage = 0;

    // 缓存：避免重复加载纹理（路径 -> Texture2D）
    private Dictionary<string, Texture2D> _texCache = new Dictionary<string, Texture2D>();

    /// <summary>卡背占位图（渐进填充期间先贴它，避免行先空着）。懒加载，只取一次。</summary>
    private Texture2D _cardBackTex;
    private bool _cardBackTried;

    /// <summary>
    /// 卡图渐进填充的批次号：每次刷新卡池/卡组都自增，旧批次在下一个 await 处自行放弃，
    /// 避免「翻页后上一页的填充还在往已销毁的节点上贴图」。
    /// </summary>
    private int _fillToken;

    // 搜索结果面板的外观资源（所有行共用一份，避免每建一行就new一份主题资源）
    private StyleBoxFlat _poolRowStyle;

    // 编辑态
    private Dictionary<string, int> _workingCards = new Dictionary<string, int>();   // 模板路径 -> 份数
    private string _workingCouncil = "res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres";

    // 卡池（模板路径列表，用于渲染）
    private List<string> _poolPaths = new List<string>();          // 过滤后用于渲染
    private List<string> _allPoolPaths = new List<string>();        // 全量，供过滤（索引不可用时的回退源）
    private string _poolFilter = "";                                // 搜索框过滤关键字
    // 秘社候选
    private List<string> _councilPaths = new List<string>();

    // 【卡池结构化检索 · 2026-10-17】索引过滤引擎与可用性标志。
    // 索引可用时：`_filter` 里的结构化条件走索引过滤（见 ApplyPoolFilter）；
    // 索引缺失/损坏：回退到改造前的"按文件名子串"逻辑（`_allPoolPaths`）。
    private DeckFilterModel _filter = new DeckFilterModel();
    /// <summary>
    /// 【2026-12-01 用户口径】卡池搜索**永不返回**的卡：纯标志/场景区，不是可构筑的牌。
    /// 取 UID 精确匹配（TK007/TK011 的 CategoryFlag 都是 0，不能靠类别位识别）。
    /// </summary>
    private static readonly string[] ExcludedSearchUids =
    {
        "TK007_xianshoubiaozhi",   // 先手标志
        "TK011_xiugesidehexinqu",  // 修格斯的核心区
    };
    private bool _indexReady;
    /// <summary>是否已尝试加载索引（含失败）。失败后不再重试，避免每次搜索都付出一次失败开销。</summary>
    private bool _indexTried;

    private const string PlayerCardsDir = "res://Cards/Data/PlayerCards";
    private const string CouncilCardsDir = "res://Cards/Data/CouncilCards";
    // 【2026-11-13】原来这里有个 `DecksDir = "res://Decks"` 并直接写进去 —— 导出包里 res:// 只读，
    // Web 版"保存卡组"因此静默失败。写入路径统一交给 DeckCatalog.SavePath（永远 user://Decks）。

    public override void _Ready()
    {
        // 【2026-10-12 清理说明】这里原来插着几十行"逐步定位标记 m1..m19"和一批实验开关
        //（--wp-min / --wp-hide / --wp-solo / --wp-norules / --wp-gtest / --wp-addscene …）。
        // 崩点已彻底查清：**Web 上从托管代码连接 `RenderingServer.FramePostDraw` 会让 wasm abort**
        //（`--wp-hooks=post` 复现；只连 `FramePreDraw`/`SceneTree.ProcessFrame` 均正常），
        // 与 DeckBuilder 的内容毫无关系 —— 之前 `--wp-min`、`--wp-hide=all`、
        // 甚至只留 0 个子节点都照样崩，就是因为探针一直挂着。
        // 诊断标记与实验开关已全部删除，只保留 `[PERF]` 阶段计时（由 --wp-perf 控制）。
        ulong __tStart = Time.GetTicksMsec();

        _poolList = GetNode<VBoxContainer>("PoolPanel/PoolScroll/PoolList");
        _poolPanel = GetNodeOrNull<Control>("PoolPanel");
        _deckScroll = GetNode<ScrollContainer>("DeckPanel/DeckScroll");
        _deckBoard = GetNode<Control>("DeckPanel/DeckScroll/DeckBoard");
        _nameEdit = GetNode<LineEdit>("DeckPanel/DeckBar/NameEdit");
        UITheme.ApplyTitle(GetNode<Label>("TitleLabel"), 38);
        UITheme.ApplyPanel(GetNode<Panel>("DeckPanel"), opacity: 0.78f);
        UITheme.ApplyPanel(GetNode<Panel>("PoolPanel"), opacity: 0.93f);
        UITheme.ApplyInset(_deckScroll, opacity: 0.26f);
        UITheme.ApplyInset(GetNode<ScrollContainer>("PoolPanel/PoolScroll"), outlined: false);
        UITheme.ApplyScrollBar(GetNode<HScrollBar>("DeckPanel/DeckHBar"));
        UITheme.ApplyLineEdit(_nameEdit);
        _countLabel = GetNode<Label>("BottomBar/CountLabel");
        _statsLabel = GetNode<Label>("BottomBar/StatsLabel");
        _countLabel.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        _statsLabel.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        // 颜色统计改图标：紧邻 StatsLabel 插入图标行；StatsLabel 只留费用文字，避免重复。
        // 【2026-11-20】原来用 HFlowContainer 会在颜色多时折行（用户报"卡组构成图标换行"）；
        // 改 HBoxContainer 强制单行；图标边长统一走 DeckFilterIcons.DisplayPixels（比正文略大）。
        _statsColorFlow = new HBoxContainer { Name = "StatsColorFlow" };
        _statsColorFlow.AddThemeConstantOverride("h_separation", 6);
        // 【2026-11-20】左对齐贴费用右侧：图标行不再 Fill 撑到最右，跟在 StatsLabel 后面按内容宽度排。
        _statsColorFlow.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        // 场景里 StatsLabel 是 size_flags_horizontal=3(ExpandFill)，会吃满剩余宽度把图标顶到最右；
        // 改 ShrinkBegin 后它只按费用文字宽度占位，图标行紧随其右（用户要的"贴在费用右侧"）。
        _statsLabel.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        // 🔴【2026-11-20 报障】场景里 StatsLabel 带 `clip_text = true`：Label 开了裁剪后**最小宽度被算成 0**
        // （Godot Label::get_minimum_size 在 clip/overrun 时把 min width 归零），配上 ShrinkBegin 就直接被压成
        // 0 宽 ⇒ 费用整段"完全不显示"。必须关掉 clip_text，让最小宽度回到文字实际宽度。
        _statsLabel.ClipText = false;
        _statsLabel.GetParent().AddChild(_statsColorFlow);
        _statsLabel.GetParent().MoveChild(_statsColorFlow, _statsLabel.GetIndex() + 1);
        // 【2026-11-21 修正】魔法领域合计：与颜色同一套「图标 + 数字」单元，紧跟颜色之后。
        // 口径＝卡组内所有卡**自身所属**的 MagicDomains 按份数求和（见 AccumulateCardDomains）；
        // 不是打出所需的领域忠诚（DomainLoyaltyRequirements）。只留图标与数字，不写「领域」两个字。
        _statsDomainFlow = new HBoxContainer { Name = "StatsDomainFlow" };
        _statsDomainFlow.AddThemeConstantOverride("h_separation", 6);
        _statsDomainFlow.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _statsLabel.GetParent().AddChild(_statsDomainFlow);
        _statsLabel.GetParent().MoveChild(_statsDomainFlow, _statsLabel.GetIndex() + 2);
        // 【2026-12-01】费用段也改图标行：与颜色/领域同形，紧跟领域之后。
        // StatsLabel 只显示「卡组构成：」前缀，费用和张数由图标行展示。
        _statsCostFlow = new HBoxContainer { Name = "StatsCostFlow" };
        _statsCostFlow.AddThemeConstantOverride("h_separation", 6);
        _statsCostFlow.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _statsLabel.GetParent().AddChild(_statsCostFlow);
        _statsLabel.GetParent().MoveChild(_statsCostFlow, _statsLabel.GetIndex() + 3);
        // 【2026-11-20 用户口径】返回按钮靠右：底栏只在"返回"左边补一个可扩张占位（stats 组保持左对齐），
        // 不动 StatsLabel/图标行自身对齐，所以卡组构成仍紧贴费用右侧。
        var backButton = GetNode<Button>("BottomBar/BackButton");
        var bottomSpacer = new Control { Name = "BottomSpacer" };
        bottomSpacer.MouseFilter = Control.MouseFilterEnum.Ignore;
        bottomSpacer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        backButton.GetParent().AddChild(bottomSpacer);
        backButton.GetParent().MoveChild(bottomSpacer, backButton.GetIndex());
        _deckLoadButton = GetNode<Button>("DeckPanel/DeckBar/LoadBtn");
        _deckLoadPanel = GetNode<PanelContainer>("DeckPanel/DeckLoadPanel");
        _deckLoadList = GetNode<VBoxContainer>("DeckPanel/DeckLoadPanel/DeckLoadScroll/DeckLoadList");
        _searchBox = GetNode<LineEdit>("PoolPanel/SearchBox");
        _councilSearch = (LineEdit)_searchBox.Duplicate(0);
        _councilSearch.Name = "CouncilSearchBox";
        _councilSearch.Visible = false;
        _searchBox.GetParent().AddChild(_councilSearch);
        UITheme.ApplyLineEdit(_councilSearch);
        _councilSearch.ClearButtonEnabled = true;
        _councilSearch.PlaceholderText = "搜秘社：编号 / 名称 / 颜色 / 组织 / 卡包 / 卡文，空格分词";
        _councilSearch.TextChanged += text => { if (_councilMode) OnSearchTextChanged(text); };
        UITheme.ApplyLineEdit(_searchBox);
        _searchBox.ClearButtonEnabled = true;
        _searchBox.TextChanged += text => { if (!_councilMode) OnSearchTextChanged(text); };
        _prevPage = GetNode<Button>("PoolPanel/PoolPager/PrevPage");
        _nextPage = GetNode<Button>("PoolPanel/PoolPager/NextPage");
        _pageLabel = GetNode<Label>("PoolPanel/PoolPager/PageLabel");
        _poolPager = GetNode<Control>("PoolPanel/PoolPager");
        _prevPage.Pressed += () => { if (!_councilMode && _poolPage > 0) { _poolPage--; RefreshPoolView(); } };
        _nextPage.Pressed += () => { if (!_councilMode && (_poolPage + 1) * PageSize < _poolPaths.Count) { _poolPage++; RefreshPoolView(); } };

        // 【筛选模式】"卡牌 / 秘社"互斥复选框：默认勾选卡牌。
        _cardModeCheck = GetNode<CheckBox>("PoolPanel/FilterModeBar/CardModeCheck");
        _councilModeCheck = GetNode<CheckBox>("PoolPanel/FilterModeBar/CouncilModeCheck");
        UITheme.ApplyCheckBox(_cardModeCheck);
        UITheme.ApplyCheckBox(_councilModeCheck);
        _syncingModeChecks = true;
        _cardModeCheck.ButtonPressed = true;
        _councilModeCheck.ButtonPressed = false;
        _syncingModeChecks = false;
        _councilMode = false;
        _cardModeCheck.Toggled += pressed => OnModeCheckToggled(true, pressed);
        _councilModeCheck.Toggled += pressed => OnModeCheckToggled(false, pressed);
        UpdateModeUi();

        // 【秘社批次】构筑限制面板：运行期动态创建（不依赖场景改动，避免 .tscn 与本类字段不同步）。
        BuildRestrictionPanel();

        // 【卡池结构化检索 · 2026-10-17】高级筛选面板（同样运行期创建）
        BuildFilterPanel();
        // 量布局用：`--wp-filter=on` 时自动展开（等价于点一下「高级筛选」）
        if (WebPerfParams.AutoExpandFilter && _filterToggleButton != null)
            _filterToggleButton.ButtonPressed = true;

        // 【2026-10-17 卡组框重做】卡组板的滚动模式 / 框外横滑条 / 排序下拉 / 本场景悬浮浮层
        BuildDeckBoardChrome();

        // 搜索防抖计时器（顶部搜索框）
        _searchTimer = new Timer();
        _searchTimer.WaitTime = 0.25f;
        _searchTimer.OneShot = true;
        AddChild(_searchTimer);
        // 【2026-11-02】顶部搜索框与高级筛选现在共用同一条"读 UI → 过滤 → 重绘"链路，
        // 避免只改上半页面板却让 _filter 里留着上一次点「搜索」时的旧值。
        _searchTimer.Timeout += ApplyFilterFromUi;

        // 高级筛选的防抖计时器（文本类条件）
        _filterDebounce = new Timer { WaitTime = FilterDebounceSeconds, OneShot = true };
        AddChild(_filterDebounce);
        _filterDebounce.Timeout += ApplyFilterFromUi;


        // 【2026-10-17】保存按钮已挪到卡组名输入框右侧（DeckPanel/DeckBar）
        var saveButton = GetNode<Button>("DeckPanel/DeckBar/SaveButton");
        UITheme.ApplyPrimaryButton(saveButton, shellFeedback: true);
        UITheme.ApplySelect(_deckLoadButton);
        foreach (var button in new[] { backButton, _prevPage, _nextPage })
            UITheme.ApplySecondaryButton(button, shellFeedback: true);
        saveButton.Pressed += OnSave;
        _deckClearButton = GetNode<Button>("DeckPanel/DeckBar/ClearButton");
        UITheme.ApplySecondaryButton(_deckClearButton, shellFeedback: true);
        _deckClearButton.Pressed += ClearEditedCards;
        // 【2026-11-29 用户口径】「删除」放在「保存」左侧：删的是**当前载入的卡组**，必须二次确认。
        var deckBar = GetNode<HBoxContainer>("DeckPanel/DeckBar");
        _deckDeleteButton = new Button
        {
            Name = "DeleteButton",
            Text = "删除",
            CustomMinimumSize = new Vector2(56f, 0f),
            TooltipText = "删除当前载入的卡组（会先弹确认框）",
        };
        UITheme.ApplyDangerButton(_deckDeleteButton, shellFeedback: true);
        deckBar.AddChild(_deckDeleteButton);
        deckBar.MoveChild(_deckDeleteButton, saveButton.GetIndex());   // 挪到「保存」左边
        _deckDeleteButton.Pressed += OnDeleteDeck;
        GetNode<Button>("BottomBar/BackButton").Pressed += OnBack;
        // 【2026-10-17】载入卡组改为"卡组名右侧的 ▾ 下拉"（与输入框合并）
        _deckLoadButton.Pressed += ToggleDeckLoadPanel;
        _deckLoadPanel.Visible = false;
        // 【2026-11-29】清单上方加一行筛选（来源 / 颜色）：PanelContainer 只能放"一个铺满的子节点"，
        // 所以把它现有的滚动区包进 VBox，筛选条独占一行、滚动区吃剩余高度。
        BuildDeckLoadChrome();
        // 【2026-11-13 实测】面板原来跟着 DeckPanel 铺满整列（1600 宽窗口下 **1040px**）：
        // 一个"选卡组"的下拉把右半边卡池全盖住，而且名字与来源角标相隔一屏。
        // 固定成 560px 的下拉宽度（不改 .tscn：anchor_right 在运行期改回 0，右边界用 offset 定）。
        _deckLoadPanel.AnchorRight = 0f;
        _deckLoadPanel.OffsetLeft = 6f;
        _deckLoadPanel.OffsetRight = 566f;
        // 【2026-11-13 实测截图】卡池行那套底样式是"半透明叠加在卡面上"，直接拿来当弹出面板
        // 会让下面这一页的字透上来（账号行与说明文字糊成一片）。弹出面板必须**几乎不透明**：
        // 它上面要压一整套分区标题 + 卡组名，可读性优先于"透出背景质感"。
        {
            var sb = new StyleBoxFlat
            {
                BgColor = UITheme.Panel,
                BorderColor = UITheme.Border,
                ShadowColor = new Color(0f, 0f, 0f, 0.32f),
                ShadowSize = 8,
                ShadowOffset = new Vector2(0, 4),
            };
            sb.SetBorderWidthAll(UITheme.PanelStroke);
            sb.SetCornerRadiusAll(8);
            sb.ContentMarginLeft = 6f;
            sb.ContentMarginRight = 6f;
            sb.ContentMarginTop = 6f;
            sb.ContentMarginBottom = 6f;
            _deckLoadPanel.AddThemeStyleboxOverride("panel", sb);
        }
        // 🔴 【2026-11-13 实测】光 `MoveToFront()` 不够：它只在**同一父节点内**重排兄弟，
        // 而本面板是 `DeckPanel` 的子节点，页面上的 `InfoPanel` / `PoolPanel` 是 `DeckPanel` 的
        // **兄弟且声明更晚** ⇒ 它们永远画在本面板之上。表现就是"面板里透出底下的卡池文字"，
        // 而且命中测试同样按这个顺序 ⇒ 重叠区的卡组行点不动。
        // `z_index` 才是跨兄弟的绘制/命中顺序（`MoveToFront` 只管同父兄弟）。
        _deckLoadPanel.ZIndex = 60;
        SetProcessInput(true);   // 用于"点下拉面板之外时自动收起"

        BackdropHelper.ApplyPageBackdrop(this, "res://Assets/Backdrops/scene_06.jpg", 0.08f);

        ulong __tBind = Time.GetTicksMsec();
        // 整段套 try/catch：Web 上「托管异常跨原生边界」会直接 abort、看不到内容；
        // 捕获后打印 ex 就能拿到异常类型/消息/托管栈，便于以后定位。
        try
        {
            ScanPool();
            ulong __tScanPool = Time.GetTicksMsec();
            ScanCouncils();
            ulong __tScanCouncil = Time.GetTicksMsec();
            RefreshDeckLoadList();
            // 【诊断】`--wp-deckload`：起真窗口截图核对"卡组库"分区版式（正常游玩恒为 false）
            if (WebPerfParams.AutoOpenDeckLoad) ToggleDeckLoadPanel();
            ulong __tLoadOpts = Time.GetTicksMsec();
            RefreshPoolView();
            ulong __tPool = Time.GetTicksMsec();

            WebPerfParams.Summary(
                $"deck._Ready scanPool={__tScanPool - __tBind}ms scanCouncil={__tScanCouncil - __tScanPool}ms "
                + $"loadOpts={__tLoadOpts - __tScanCouncil}ms refreshPool={__tPool - __tLoadOpts}ms "
                + $"(" + PageSize + $" 行/页) readyTotal={__tPool - __tStart}ms");

            // 进入编辑页显示哪个卡组：
            //   ① 显式带入的编辑目标（房间/主菜单）优先；
            //   ② 否则载入"上次使用的卡组" —— 与房间页的默认卡组**同一逻辑**
            //      （DeckSelection.ResolveDefault：偏好记录 > default_deck.json > 目录第一个）。
            // 注意：这里**只读不写**。"打开看一眼编辑页"不应该被记成一次选择，否则默认卡组会莫名漂移。
            string editPath = GameManager.Instance.EditingDeckPath;
            if (string.IsNullOrEmpty(editPath)) editPath = DeckSelection.ResolveDefault();

            if (!string.IsNullOrEmpty(editPath) && FileAccess.FileExists(editPath))
            {
                LoadDeckFromFile(editPath);
                GD.Print($"【DeckBuilder】进入编辑页：载入默认卡组 {editPath}");
            }
            else
            {
                RefreshDeckView();
            }

            WebPerfParams.Summary($"deck._Ready done total={Time.GetTicksMsec() - __tStart}ms");
            StartFirstFrameProbe();
            // 首帧后布局已就绪：按像素排布高级筛选区并把 PoolScroll 顶边钉到位
            Callable.From(ReflowPoolTop).CallDeferred();
            // 【2026-10-17 卡组框重做】列高 = 卡组框可视高度，必须等首帧布局完成才能量到真像素
            Callable.From(RecomputeDeckLayout).CallDeferred();
            if (GetViewport() != null) GetViewport().SizeChanged += OnViewportResized;
            // 【2026-10-17】索引加载实测约 170ms（System.Text.Json 首次反序列化偏慢），
            // 放在 _Ready 里会白白拖慢"进卡组编辑"。改为进屏 0.4s 后空闲预热：
            // 用户点开「高级筛选」再点「搜索」时索引早已就绪，首次结构化搜索无需等待。
            StartIndexWarmup();
        }
        catch (System.Exception __ex)
        {
            // 若这行能打出来，说明是「托管异常」而不是原生 abort —— 异常全文就是根因。
            GD.PrintErr("【DeckBuilder】_Ready 抛出托管异常");
            GD.PrintErr("  类型: " + __ex.GetType().FullName);
            GD.PrintErr("  消息: " + __ex.Message);
            GD.PrintErr("  托管栈: " + __ex.StackTrace);
        }
    }

    // ============================================================
    // 【性能埋点】首帧探针 —— 字形栅格化 / 首帧 GPU 上传都发生在**渲染阶段**，
    // 纯 C# 计时器抓不到；用渲染帧信号打时间戳才能量出来。定位完成后可整段删除。
    // ============================================================
    private ulong _probeStart;
    private int _probeFrames;
    private bool _preDrawSeen;
    private bool _postConnected;

    private void StartFirstFrameProbe()
    {
        if (!WebPerfParams.FrameProbe) return;

        _probeStart = Time.GetTicksMsec();
        _probeFrames = 0;
        _probeStopped = false;
        WebPerfParams.Summary($"probe start (+{_probeStart}ms 引擎 uptime)");

        // 钩子 A：渲染帧信号（含绘制期开销，最能抓到字形栅格化/首次纹理上传）
        // 【2026-10-12 重大发现 —— Web 上禁止连接 FramePostDraw】
        //   A/B 实测（同一份构建，只改 index.html 的 args）：
        //     · `--wp-hooks=post`（只连接 FramePostDraw）→ **首帧立刻 Aborted，心跳 0 条**；
        //     · `--wp-hooks=pre` （只连接 FramePreDraw） → 存活 16s、240fps；
        //     · `--wp-hooks=proc`（只连接 ProcessFrame） → 存活 19s、240fps；
        //     · `--wp-noprobe`   （全不连接）            → 存活 39s、240fps。
        //   ⇒ 唯一致命的是 **RenderingServer.FramePostDraw**；且 `--wp-quietprobe`
        //     （回调体什么都不做）也崩 ⇒ 崩因是"连接该信号"本身，与回调内容无关。
        //   这条曾经让 Web 版一进 DeckBuilder 就 abort（看起来像"卡死、点不动"），
        //   因为 `DevFlags.FrameProbe` 默认 true —— 见 Script/DevFlags.cs。
        //   下面用 OS.HasFeature("web") 做**硬保险**，任何人以后误开开关都不会再崩 Web。
        bool isWeb = OS.HasFeature("web");
        _postConnected = !isWeb;
        if (_postConnected) RenderingServer.Singleton.FramePostDraw += OnProbeFramePostDraw;
        // 钩子 A2：draw 之前一发（Web 上安全）。用来把耗时钉在「逻辑流程」还是「绘制」。
        RenderingServer.Singleton.FramePreDraw += OnProbeFramePreDraw;
        // 钩子 B：逻辑帧信号（抓到布局 / 节点处理耗时）
        GetTree().ProcessFrame += OnProbeProcessFrame;
    }

    private void OnProbeFramePreDraw()
    {
        if (_preDrawSeen) return;
        _preDrawSeen = true;
        WebPerfParams.Summary($"frame_pre_draw +{Time.GetTicksMsec() - _probeStart}ms（首帧绘制已开始）");
        // Web 上没有 post 钩子来收尾（连接它必崩），所以这里自己摘钩子，
        // 否则 ProcessFrame/FramePreDraw 的钩子会一直挂着、每帧刷日志。
        if (!_postConnected) StopFirstFrameProbe();
    }

    private void OnProbeFramePostDraw()
    {
        WebPerfParams.Summary($"frame_post_draw#{_probeFrames} +{Time.GetTicksMsec() - _probeStart}ms "
                            + $"fps={Engine.GetFramesPerSecond()}");
        if (++_probeFrames < 4) return;
        StopFirstFrameProbe();
    }

    private void OnProbeProcessFrame()
    {
        WebPerfParams.Log($"process_frame +{Time.GetTicksMsec() - _probeStart}ms");
    }

    private void StopFirstFrameProbe()
    {
        _probeStopped = true;
        RenderingServer.Singleton.FramePostDraw -= OnProbeFramePostDraw;
        RenderingServer.Singleton.FramePreDraw -= OnProbeFramePreDraw;
        GetTree().ProcessFrame -= OnProbeProcessFrame;
        WebPerfParams.Summary("probe done");
    }

    // ============================================================
    // 【诊断埋点，默认关闭】只由运行时开关 `--wp-probe` 打开（见 DevFlags.FrameProbe 的说明）。
    // 之所以保留而没删：Godot 的日志没有时间戳、CDP 又会回放缓存日志，
    // "页面到底活到了第几秒"只能靠这条每秒心跳来证明。交付版（无 --wp-probe）完全静默。
    // ⚠️ 注意：绝不能在 Web 上连接 RenderingServer.FramePostDraw（会 wasm abort）。
    // ============================================================
    private int _processTicks;
    private ulong _lastBeatMs;
    private bool _probeStopped = true;

    /// <summary>
    /// 【2026-10-17】点在下拉面板与 ▾ 按钮之外时自动收起卡组载入列表（按钮自身的点击交给 Toggle 处理）。
    /// 用 `_Input` 而不是给整个界面挂"点击穿透"监听：本界面控件很多，逐个挂会碎成一地。
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        // 【2026-11-20·用户口径】卡图悬浮时滚轮＝放大/缩小整卡浮层（与战场共用同一份比例：
        // `CardHoverPreview.UserZoom`，上限 2/3 屏高）。
        // 【2026-11-22·用户口径】但**只有指针在同一张卡上静止满 2s**（`AnyWheelZoomArmed`）才接管：
        // 否则卡池列表、卡组框的滚轮滚动会被这条分支吃掉 —— 默认用途是滚动列表。
        if (@event is InputEventMouseButton wheel && wheel.Pressed
            && (wheel.ButtonIndex == MouseButton.WheelUp || wheel.ButtonIndex == MouseButton.WheelDown)
            && CardHoverPreview.TryHandleWheel(wheel.ButtonIndex, GetViewportRect().Size.Y))
        {
            AcceptEvent();
            return;
        }

        if (_deckLoadPanel == null || !_deckLoadOpen) return;
        // 【2026-11-29】清单里的"来源 / 颜色"下拉弹的是独立 Window：点弹窗里的项**不算**点面板外面，
        // 否则会出现"选项还没选完、整个清单先收了"。
        if (IsDeckFilterPopupVisible()) return;
        // 提示/确认弹窗开着时也不收清单：否则点弹窗（必然在面板外）会把背后的清单一起关掉
        if (_deckModal != null && GodotObject.IsInstanceValid(_deckModal)) return;
        if (!(@event is InputEventMouseButton mb) || !mb.Pressed) return;

        Vector2 pos = mb.GlobalPosition;
        if (_deckLoadPanel.GetGlobalRect().HasPoint(pos)) return;
        if (_deckLoadButton != null && _deckLoadButton.GetGlobalRect().HasPoint(pos)) return;
        HideDeckLoadPanel();
    }

    public override void _Process(double delta)
    {
        // 【账号 · 2026-11-13】**组卡器也要驱动大厅会话**（0 项副作用，1 行必需）：
        //   会话由 OnlineClientContext 持有。大厅点返回会断开，首页登录后可直接沿用连接。
        //   但 `ClientSession.Poll()` 每帧只能被驱动一次，全凭"当前活着的页面"来调 ——
        //   组卡器原先不调 ⇒ socket 不再被读，心跳发不出去，服务端 300s 空闲超时把连接掐掉，
        //   于是"登录了却提示卡组只存本地"（用户报障）。这里补上轮询，登录态与云端保存才真正延续过来。
        //   `LocalMatchLauncher` 的两条会话不在 context 里，不会与本行重复驱动同一个 peer。
        Script.UI.Online.OnlineClientContext.Session?.Poll();

        // 【2026-10-17 卡组框重做】这两项与性能探针无关，必须每帧跑：
        //   ① 卡池/秘社行"整行悬浮预览"（必须在卡组板悬浮之前：两者共用一个浮层）；
        //   ② 卡组板悬浮解析（含悬浮时浮出的 +/- 微按钮）；
        //   ③ 框外横滑条跟随内建横滑条（滚轮滚动时同步）。
        TickRowHover();
        UpdateDeckHover();
        SyncDeckHBarFromScroll();

        if (!WebPerfParams.FrameProbe) return;

        _processTicks++;
        ulong now = Time.GetTicksMsec();
        if (_processTicks <= 10)
            WebPerfParams.Log($"deck._Process 第 {_processTicks} 次 +{now - _probeStart}ms");

        if (now - _lastBeatMs >= 1000)
        {
            _lastBeatMs = now;
            GD.Print("[BEAT] deck 存活 ticks=" + Script.IO.WebSafeText.Int(_processTicks)
                   + " fps=" + Script.IO.WebSafeText.Int((int)Engine.GetFramesPerSecond())
                   + " nodes=" + Script.IO.WebSafeText.Int(GetTree().GetNodeCount()));
        }
    }

    public override void _ExitTree()
    {
        if (GetViewport() != null) GetViewport().SizeChanged -= OnViewportResized;
        if (_hoverPreview != null) _hoverPreview.HidePreview();
        // 场景切换时若探针还没摘干净，会在已释放的节点上调回调
        if (!_probeStopped)
        {
            try { StopFirstFrameProbe(); } catch { /* 已随场景释放 */ }
        }
    }

    // ============================================================
    // 扫描卡池 / 秘社
    // ============================================================
    private void ScanPool()
    {
        _allPoolPaths.Clear();
        // 导出安全的递归扫描（导出包内 .tres 会变成 "xxx.tres.remap"，见 Script/IO/ResourceDirScan.cs）
        Script.IO.ResourceDirScan.TresRecursiveInto(PlayerCardsDir, _allPoolPaths);
        _allPoolPaths.RemoveAll(CardSearchIndex.IsAlternateFace);
        // 【2026-10-12】显式 StringComparer.Ordinal：无参 List<T>.Sort() 用文化敏感比较器（走 ICU），
        // Web 版运行时没有 ICU，会 abort。卡池路径是 ASCII，序数排序与原先结果一致。
        _allPoolPaths.Sort(System.StringComparer.Ordinal);
        GD.Print($"【DeckBuilder】扫描到卡池 {_allPoolPaths.Count} 张");
        ApplyPoolFilter();
    }

    /// <summary>卡池搜索排除判据（UID 精确，ASCII 序数比较，不碰 ICU）。</summary>
    private static bool IsExcludedSearchUid(string uid)
    {
        if (string.IsNullOrEmpty(uid)) return false;
        foreach (var x in ExcludedSearchUids)
            if (string.Equals(uid, x, System.StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>索引缺失时的回退排除判据：按文件名前缀（卡号＋下划线）识别同一张卡。</summary>
    private static bool IsExcludedSearchPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        string stem = System.IO.Path.GetFileNameWithoutExtension(path) ?? "";
        foreach (var x in ExcludedSearchUids)
        {
            int cut = x.IndexOf('_');
            string prefix = cut > 0 ? x.Substring(0, cut + 1) : x;
            if (stem.StartsWith(prefix, System.StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>
    /// 指示物卡（TK 编号／TK 目录）判据：与 `TokenLifecycleRule.IsTokenTemplate` 同源口径，
    /// 但这里只有路径、还没有模板对象，所以按 UID 前缀＋目录判断（同样不能用类别位）。
    /// </summary>
    private static bool IsTokenPoolPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (path.IndexOf("/PlayerCards/TK/", System.StringComparison.Ordinal) >= 0) return true;
        string stem = System.IO.Path.GetFileNameWithoutExtension(path) ?? "";
        return stem.StartsWith("TK", System.StringComparison.Ordinal);
    }

    // 根据顶部搜索框的关键字过滤卡池（两种模式各自叠加高级筛选）
    private void ApplyPoolFilter()
    {
        _poolPage = 0;   // 过滤后回到第一页

        // 【2026-10-12 Web 修复】`.Trim()` 保留（待验证），但大小写折叠必须换成手写 ASCII 版：
        // 实测 `ToLowerInvariant()` 在 Web 上同样让 wasm abort（TextInfo 仍走原生）。
        // 卡池过滤只需要 ASCII 语义（卡号/英文名/中文名），手写折叠行为一致。
        // 【2026-10-17】顺带把判空/裁剪也换成 ASCII 版：`string.IsNullOrWhiteSpace` / `Trim()`
        // 的空白判定同样可能落到 Unicode 类别表（见 WebSafeText 类头），换掉更保险、对卡号搜索无行为差异。
        string f = WebSafeText.IsNullOrWhiteSpaceAscii(_poolFilter)
            ? ""
            : WebSafeText.ToLowerAscii(WebSafeText.TrimAscii(_poolFilter));

        if (_councilMode)
        {
            _councilFilterPaths.Clear();
            var tokens = DeckFilterModel.SplitTokens(f);
            foreach (var path in _councilPaths)
            {
                var card = CardTemplateLookup.LoadCouncilByPath(path);
                if (card != null && MatchesCouncil(card, tokens)) _councilFilterPaths.Add(path);
            }
            return;
        }

        _poolPaths.Clear();

        // 【2026-10-17 · 检索目标互换】→【2026-11-29 用户口径再改】
        //   顶部搜索框 → **全字段关键字**（KeywordQuery：卡号/卡名/副卡名/类别/领域/颜色/组织/
        //                子类别/效果文，任一命中即可，空格分词、词间 AND，见 CardSearchText）；
        //   高级筛选里的「卡名」框 → **卡名**（NameQuery，只比卡名子串，见 ApplyFilterFromUi）。
        //   两者都是"AND"关系，与其它结构化条件共同收窄结果。
        _filter.KeywordQuery = _poolFilter;
        _filter.PrepareForSearch();
        // 关键字属于"结构化条件"，走索引匹配（SearchBlobFold）；`UidQuery` 已无 UI 入口，
        // 但保留这个兜底判据：模型上仍可能被测试/脚本设置，不能静默忽略。
        if (_filter.HasStructured || !WebSafeText.IsNullOrWhiteSpaceAscii(_filter.UidQuery))
            EnsureIndexForStructured();
        if (_indexReady)
        {
            var cards = CardSearchIndex.Cards;
            bool needStruct = _filter.HasStructured;
            ulong __tF = Time.GetTicksMsec();
            for (int i = 0; i < cards.Count; i++)
            {
                var e = cards[i];
                if (!_filter.MatchesUid(e)) continue;
                if (needStruct && !_filter.Matches(e)) continue;
                // 【2026-12-01】排除卡必须在所有筛选条件通过后最后剔除，
                // 否则「排除卡命中」与「其它条件」的组合会把它重新带回来。
                if (IsExcludedSearchUid(e.UID) || IsExcludedSearchPath(e.ResPath)) continue;
                _poolPaths.Add(e.ResPath);
            }
            WebPerfParams.Summary("deck.filter hits=" + WebSafeText.Int(_poolPaths.Count)
                + " ms=" + WebSafeText.Int((int)(Time.GetTicksMsec() - __tF)));
            return;
        }

        // 回退（索引不可用/失败）：中文卡名必须靠索引里的 `NameFold` 才能匹配，
        // 没有索引就只能退化为"按文件名（含卡号/拼音 UID）子串"——即此时输入中文卡名搜不到。
        // 索引由构建期 `CardIndexRunner` 生成并随仓库提交，正常打包必然存在；
        // 这里只在异常情况下兜底，并**只在第一次**打一条告警，避免每敲一个字就刷屏。
        if (f.Length > 0 && !_fallbackWarned)
        {
            _fallbackWarned = true;
            GD.PrintErr("【DeckBuilder】卡池索引不可用：顶部搜索框已退化为按卡号/文件名匹配（中文卡名搜不到）。请重跑 CardIndexRunner");
        }
        if (f.Length == 0)
        {
            foreach (var p in _allPoolPaths)
                if (!IsExcludedSearchPath(p)) _poolPaths.Add(p);
        }
        else
        {
            foreach (var p in _allPoolPaths)
            {
                if (IsExcludedSearchPath(p)) continue;
                string file = WebSafeText.ToLowerAscii(System.IO.Path.GetFileNameWithoutExtension(p));
                if (file.Contains(f))
                    _poolPaths.Add(p);
            }
        }
    }

    /// <summary>回退告警是否已打过（只打一次）。</summary>
    private bool _fallbackWarned;

    private Timer _searchTimer;

    private void OnSearchTextChanged(string newText)
    {
        _poolFilter = newText;
        // 防抖：停止输入 250ms 后才真正过滤+刷新，避免每字符全量重载导致卡死/闪退
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    // ============================================================
    // 【筛选模式】卡牌 / 秘社 互斥切换
    // ============================================================
    /// <summary>
    /// 两个复选框互斥：勾选一个自动取消另一个；取消一个自动勾选另一个（始终恰好有一个处于勾选态）。
    /// 切换后立即重算过滤 + 重绘卡池，保证结果与展示同步。
    /// </summary>
    private void OnModeCheckToggled(bool isCardCheck, bool pressed)
    {
        if (_syncingModeChecks) return;
        _syncingModeChecks = true;
        _searchTimer?.Stop();
        _filterDebounce?.Stop();
        if (_councilMode) _councilExpanded = _filterExpanded;
        else _playerExpanded = _filterExpanded;
        _councilMode = isCardCheck ? !pressed : pressed;
        _poolFilter = (_councilMode ? _councilSearch : _searchBox).Text;
        _cardModeCheck.ButtonPressed = !_councilMode;
        _councilModeCheck.ButtonPressed = _councilMode;
        _syncingModeChecks = false;

        UpdateModeUi();
        ApplyFilterFromUi();
        GD.Print($"【DeckBuilder】切换筛选模式 → {(_councilMode ? "秘社" : "卡牌")}");
    }

    /// <summary>按当前模式同步提示文案与控件显隐（秘社候选只有十余张，无需分页）。</summary>
    private void UpdateModeUi()
    {
        _searchBox.Visible = !_councilMode;
        _councilSearch.Visible = _councilMode;
        _searchBox.PlaceholderText = "搜任意字段：卡号/卡名/类别/领域/颜色/组织/子类别/效果文，空格分词";
        if (_poolPager != null) _poolPager.Visible = !_councilMode;
        if (_filterToggleButton == null) return;
        _filterBox.Visible = !_councilMode;
        _councilFields.Visible = _councilMode;
        bool expanded = _councilMode ? _councilExpanded : _playerExpanded;
        _filterToggleButton.SetPressedNoSignal(expanded);
        OnFilterToggleToggled(expanded);
    }

    private static string CouncilPack(CouncilCardData card)
    {
        string uid = card.UID ?? "";
        return uid.Length >= 4 && uid.StartsWith("MS", System.StringComparison.Ordinal)
            ? uid.Substring(2, 2) : "";
    }

    private bool MatchesCouncil(CouncilCardData card, string[] tokens)
    {
        string pack = CouncilPack(card);
        string org = string.IsNullOrEmpty(card.Organization) ? OrgNoneLabel : card.Organization;
        if (_councilColor.Selected > 0 && !card.Colors.Contains((CardColor)(_councilColor.Selected - 1))) return false;
        if (_councilOrg.Selected > 0 && org != _councilOrg.GetItemText(_councilOrg.Selected)) return false;
        if (_councilPack.Selected > 0 && pack != _councilPack.GetItemMetadata(_councilPack.Selected).AsString()) return false;
        if (tokens == null) return true;

        string fields = $"{card.UID} {card.CardName} {card.SubType} {org} {CardCode.PackNameOf(pack)} {card.CardText}";
        foreach (var color in card.Colors)
            if ((int)color >= 0 && (int)color + 1 < FilterColorNames.Length)
                fields += " " + FilterColorNames[(int)color + 1] + "色";
        fields = WebSafeText.ToLowerAscii(fields);
        foreach (var token in tokens)
            if (!fields.Contains(token, System.StringComparison.Ordinal)) return false;
        return true;
    }

    private void FillCouncilOptions()
    {
        var packs = new HashSet<string>(System.StringComparer.Ordinal);
        var orgs = new SortedSet<string>(System.StringComparer.Ordinal);
        foreach (var path in _councilPaths)
        {
            var card = CardTemplateLookup.LoadCouncilByPath(path);
            if (card == null) continue;
            packs.Add(CouncilPack(card));
            orgs.Add(string.IsNullOrEmpty(card.Organization) ? OrgNoneLabel : card.Organization);
        }
        _councilOrg.Clear();
        _councilOrg.AddItem(OrgAnyLabel);
        foreach (var org in orgs)
        {
            var icon = DeckFilterIcons.HasOrgIcon(org) ? DeckFilterIcons.OrgIcon(org) : null;
            if (icon == null) _councilOrg.AddItem(org);
            else _councilOrg.AddIconItem(DeckFilterIcons.SizedIcon(icon), org);
        }
        _councilPack.Clear();
        _councilPack.AddItem(FilterPackAnyLabel);
        foreach (string code in CardCode.PackCodes)
        {
            if (!packs.Contains(code)) continue;
            _councilPack.AddItem(CardCode.PackNameOf(code));
            _councilPack.SetItemMetadata(_councilPack.ItemCount - 1, code);
        }
    }

    private void ScanCouncils()
    {
        _councilPaths.Clear();
        // 秘社按系列分子目录，需递归扫描；同样统一走导出安全的扫描工具
        Script.IO.ResourceDirScan.TresRecursiveInto(CouncilCardsDir, _councilPaths);
        _councilPaths.RemoveAll(path => Script.IO.CardTemplateLookup.LoadCouncilByPath(path)?.CanBeInitialCouncil == false);
        _councilPaths.Sort(System.StringComparer.Ordinal);
        FillCouncilOptions();
        ApplyPoolFilter();
        GD.Print($"【DeckBuilder】扫描到秘社 {_councilPaths.Count} 张");
    }

    // ============================================================
    // 【2026-10-17】卡组名输入框 + 右侧 ▾ 下拉（合并"新建/载入"与"卡组名"）
    //   下拉用"场景内面板"而不是 PopupMenu：Popups 是 Window，在 viewport 拉伸下
    //   屏幕坐标与控件坐标会错位（Web 导出尤其明显）；面板方案定位确定、样式也好统一。
    // ============================================================
    private const int DeckLoadRowH = 34;
    private const int DeckLoadMaxH = 420;

    // ============================================================
    // 【账号/来源 UI · 2026-11-13 用户口径】"云端卡组 / 本地卡组"的呈现改成**分区 + 角标**，
    // 视觉沿用对战界面里"附属区 / 封印区"那套语言：金色小胶囊标题 + 每行右侧一枚来源角标。
    //
    // 为什么不再用"名字（云端）"这种文字后缀：
    //   · 后缀混在名字里，玩家扫列表时读不出"我这两份是不是同一个东西"；
    //   · 分区之后，"云端就是跟着账号走、本地只在这台机器、内置是随包的"这三件事
    //     靠位置 + 颜色就能说清，不用每个人都去读那三个字。
    // ============================================================
    private static readonly Color SourceCloudTint = new Color(1f, 0.86f, 0.55f, 1f);   // 金：跟着账号走
    private static readonly Color SourceLocalTint = new Color(0.62f, 0.82f, 1f, 1f);    // 蓝：只在这台设备
    private static readonly Color SourceBuiltinTint = new Color(0.66f, 0.66f, 0.72f, 1f); // 灰：随包只读

    /// <summary>重建下拉里的卡组清单：账号行 →（新建卡组）→ 云端区 → 本地区 → 内置区。</summary>
    private void RefreshDeckLoadList()
    {
        if (_deckLoadList == null) return;
        _deckLoadGroups = DeckCatalog.GroupBySource();
        FilterDeckLoadList();
    }

    private void FilterDeckLoadList()
    {
        if (_deckLoadGroups == null) return;
        ClearChildren(_deckLoadList);
        if (_deckLoadList.GetParent() is ScrollContainer scroll) scroll.ScrollVertical = 0;

        // ① 账号行：玩家在组卡界面必须能直接看出"我现在是登录还是游客"，
        //    否则"为什么保存没上云"只能靠猜（这正是本批要修的报障）。
        _deckLoadList.AddChild(MkAccountRow());

        // ② 新建（清空当前编辑内容）—— 也挂一枚角标，让它的名字与下面各区卡组名对齐
        _deckLoadList.AddChild(MkDeckRow("（新建卡组）", null, DeckCatalog.DeckSource.Builtin,
            SourceBuiltinTint, "新建"));

        // ③ 按来源分区（顺序＝优先级：云端 ＞ 本地 ＞ 内置，与 DeckCatalog 的去重口径一致）
        // 【2026-11-13 用户口径】**云端区与本地区永远显示**，空的时候给一句说明而不是整块消失：
        //   游客的云端区本来就是空的，如果按"空区不显示"处理，玩家看到的就只有「本地 / 内置」，
        //   会以为"云端卡组"这个功能根本没有（用户实测第一反应就是这个）。
        int shown = 0;
        foreach (var group in _deckLoadGroups)
        {
            if (!_deckLoadFilters.MatchesSource(group.Key)) continue;
            var paths = group.Value.FindAll(_deckLoadFilters.Matches);
            shown += paths.Count;
            string filteredHint = group.Value.Count > 0 && paths.Count == 0
                ? "该来源下没有匹配的卡组" : null;
            switch (group.Key)
            {
                case DeckCatalog.DeckSource.Cloud:
                    AddDeckZone("云端卡组", "跟着账号走，换设备也在", paths, group.Key, SourceCloudTint,
                        filteredHint ?? MkCloudZoneEmptyHint());
                    break;
                case DeckCatalog.DeckSource.Local:
                    AddDeckZone("本地卡组", "只在这台设备", paths, group.Key, SourceLocalTint,
                        filteredHint ?? "还没有本地卡组：保存一份就会出现在这里");
                    break;
                default:
                    AddDeckZone("内置卡组", "随包样例，只读", paths, group.Key, SourceBuiltinTint, filteredHint);
                    break;
            }
        }

        // 筛完一张都没有：给一句可执行的说明，别让玩家以为"卡组全没了"
        if (shown == 0)
            _deckLoadList.AddChild(MkZoneEmptyRow("没有匹配的卡组，请调整搜索词或筛选条件。", SourceLocalTint));

        // 面板高度按内容收紧（多了分区标题与筛选条，不能再按"行数 × 行高"硬算）
        float barH = (_deckLoadFilterBar != null && GodotObject.IsInstanceValid(_deckLoadFilterBar))
            ? _deckLoadFilterBar.GetCombinedMinimumSize().Y + 6f
            : 0f;
        int content = (int)_deckLoadList.GetCombinedMinimumSize().Y + 12;
        _deckLoadPanel.OffsetBottom = 42f + barH + Mathf.Clamp(content, DeckLoadRowH + 12, DeckLoadMaxH);
    }


    private void AddDeckZone(string title, string hint, List<string> paths,
        DeckCatalog.DeckSource source, Color tint, string emptyHint)
    {
        // 空区也要显示标题（见调用处注释）；`emptyHint == null` 表示空区直接不显示（内置区）
        if (paths.Count == 0 && emptyHint == null) return;

        _deckLoadList.AddChild(MkZoneHeader(title, hint, paths.Count, tint));

        if (paths.Count == 0)
        {
            _deckLoadList.AddChild(MkZoneEmptyRow(emptyHint, tint));
            return;
        }

        foreach (string p in paths)
            _deckLoadList.AddChild(MkDeckRow(DeckCatalog.DisplayName(p), p, source, tint));
    }

    /// <summary>云端区的空态说明：游客与"已登录但这次还没同步"要分开讲，否则玩家不知道该做什么。</summary>
    private string MkCloudZoneEmptyHint()
    {
        bool bound = Script.IO.OnlineClientPrefs.AccountBound
                     && !string.IsNullOrEmpty(Script.IO.OnlineClientPrefs.LoginName);
        return bound
            ? "暂未同步到云端卡组：进入联机大厅后会自动同步"
            : "未登录：登录后这里会出现你的云端卡组（游客不能用云端卡组）";
    }

    /// <summary>空区占位行（不可点，纯说明；左侧与卡组名对齐，右侧不挂来源角标）。</summary>
    private Control MkZoneEmptyRow(string text, Color tint)
    {
        var lb = new Label
        {
            Text = text,
            ClipText = true,
            CustomMinimumSize = new Vector2(0, 24),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        lb.AddThemeFontSizeOverride("font_size", 11);
        lb.AddThemeColorOverride("font_color", new Color(tint.R, tint.G, tint.B, 0.72f));
        lb.MouseFilter = Control.MouseFilterEnum.Ignore;
        return lb;
    }

    /// <summary>分区标题：一枚胶囊（"云端卡组" + 数量）＋ 右侧一行灰字说明。</summary>
    private Control MkZoneHeader(string title, string hint, int count, Color tint)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 26) };
        row.AddThemeConstantOverride("separation", 8);
        row.MouseFilter = Control.MouseFilterEnum.Ignore;

        var pill = MkPill(title + " " + Script.IO.WebSafeText.Int(count), tint, 12);
        row.AddChild(pill);

        var tip = new Label { Text = hint, ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        tip.AddThemeFontSizeOverride("font_size", 11);
        tip.AddThemeColorOverride("font_color", new Color(0.62f, 0.62f, 0.68f, 1f));
        tip.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(tip);
        return row;
    }

    /// <summary>账号状态行：登录名 / 游客 + 云同步是否可用（决定"保存会不会上云"）。</summary>
    private Control MkAccountRow()
    {
        bool bound = Script.IO.OnlineClientPrefs.AccountBound
                     && !string.IsNullOrEmpty(Script.IO.OnlineClientPrefs.LoginName);
        bool online = OnlineClientContext.Session is { IsConnected: true, IsHelloAcked: true }
                      && !string.IsNullOrEmpty(OnlineClientPrefs.AuthToken);

        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 24) };
        row.AddThemeConstantOverride("separation", 8);
        row.MouseFilter = Control.MouseFilterEnum.Ignore;

        string who = bound ? "账号：" + Script.IO.OnlineClientPrefs.LoginName : "游客";
        row.AddChild(MkPill(who, bound ? SourceCloudTint : SourceBuiltinTint, 11));

        var state = new Label { ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        state.AddThemeFontSizeOverride("font_size", 11);
        state.VerticalAlignment = VerticalAlignment.Center;
        if (!bound)
        {
            state.Text = "未登录：卡组只存这台设备（登录后自动同步到云端）";
            state.AddThemeColorOverride("font_color", new Color(0.62f, 0.62f, 0.68f, 1f));
        }
        else if (online)
        {
            state.Text = "已连接服务端：保存会同时写入云端";
            state.AddThemeColorOverride("font_color", UITheme.Success);
        }
        else
        {
            state.Text = "当前显示云端缓存，保存或删除云端卡组时将尝试重连";
            state.AddThemeColorOverride("font_color", UITheme.Gold);
        }
        row.AddChild(state);
        return row;
    }

    /// <summary>
    /// 小胶囊（对角标风格的最小复用）：圆角底 + 1px 描边 + 同色系文字。
    /// 与卡面上的"附×N / 封×N"同一个视觉家族 —— 玩家一眼就知道它是"标签"而不是可点的按钮。
    /// </summary>
    private static Control MkPill(string text, Color tint, int fontSize)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var sb = new StyleBoxFlat
        {
            BgColor = new Color(tint.R, tint.G, tint.B, 0.16f),
            BorderColor = new Color(tint.R, tint.G, tint.B, 0.55f),
        };
        sb.SetBorderWidthAll(1);
        sb.SetCornerRadiusAll(9);
        sb.ContentMarginLeft = 8f;
        sb.ContentMarginRight = 8f;
        sb.ContentMarginTop = 2f;
        sb.ContentMarginBottom = 2f;
        panel.AddThemeStyleboxOverride("panel", sb);

        var lb = new Label { Text = text };
        lb.AddThemeFontSizeOverride("font_size", fontSize);
        lb.AddThemeColorOverride("font_color", tint);
        lb.VerticalAlignment = VerticalAlignment.Center;
        panel.AddChild(lb);
        return panel;
    }

    /// <summary>下拉里的一行：左侧来源角标（贴在名字前）＋ 右侧名字按钮（整行可点）。</summary>
    private Control MkDeckRow(string text, string path, DeckCatalog.DeckSource source, Color tint,
        string pillText = null)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, DeckLoadRowH) };
        row.AddThemeConstantOverride("separation", 6);

        // 角标放**名字左边**：面板有 1000px 宽时，挂在行尾会让"名字"和"来源"隔着一整个屏幕
        // （第一版实测就是这样，等于没有角标）。贴左之后读起来是「云端 · 卡组名」。
        string label = pillText
                     ?? (source == DeckCatalog.DeckSource.Cloud ? "云端"
                       : source == DeckCatalog.DeckSource.Local ? "本地" : "内置");
        var pill = MkPill(label, tint, 10);
        pill.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(pill);

        row.AddChild(MkDeckButton(text, path));
        return row;
    }

    /// <summary>
    /// 一行卡组的可点区域：按卡组名载入（`path == null` ＝「（新建卡组）」清空编辑态）。
    /// 文字只用**卡组名**，来源由右侧角标与所在分区表达（不再拼"（云端）"后缀）。
    /// </summary>
    private Button MkDeckButton(string text, string path)
    {
        var b = new Button
        {
            Text = text,
            Alignment = HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(0, DeckLoadRowH),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
        };
        UITheme.ApplyCompactButton(b);
        b.Pressed += () =>
        {
            HideDeckLoadPanel();
            if (path == null)
            {
                ClearWorkingDeck();
            }
            else
            {
                LoadDeckFromFile(path);
                // 【2026-10-20】在编辑页选中卡组 = 把该卡组设为新的"默认卡组"
                //（写盘 + 同步本场 GameManager，房间页/开局立刻生效）。
                DeckSelection.Remember(path);
                GD.Print($"【DeckBuilder】已将该卡组设为默认：{path}");
            }
        };
        return b;
    }


    /// <summary>"（新建卡组）"：清空编辑态（与原先选到第 0 项的语义一致）。</summary>
    private void ClearWorkingDeck()
    {
        _workingCards.Clear();
        _nameEdit.Text = "";
        RefreshDeckView();
        GD.Print("【DeckBuilder】已切换为新建卡组");
    }

    // 只修改编辑副本，保留当前文件关联和输入中的名称。
    private void ClearEditedCards()
    {
        HideDeckLoadPanel();
        _hoverPreview?.HidePreview();
        _workingCards.Clear();
        _workingCouncil = "";
        RefreshDeckView();
        if (_councilMode) RefreshPoolView();
    }

    private void ToggleDeckLoadPanel()
    {
        if (_deckLoadPanel == null) return;
        if (_deckLoadOpen) { HideDeckLoadPanel(); return; }
        RefreshDeckLoadList();          // 每次展开都重扫一遍，保存/外部新增文件后立刻可见
        _deckLoadOpen = true;
        PopupTransition.ShowPanel(_deckLoadPanel);
        _deckLoadPanel.MoveToFront();
        _deckLoadFilters.Search.GrabFocus();
        _deckLoadFilters.Search.SelectAll();
        // 展开的瞬间就把"整卡悬浮预览 + 组悬浮态"收掉：预览是独立浮层，层级比面板高，
        // 留在屏幕上会正好盖住面板顶部（玩家看到的是"卡片预览挡住了卡组列表"）。
        if (_hoverGroupNode != null)
        {
            SetGroupHoverChrome(_hoverGroupNode, false);
            _hoverGroupNode = null;
        }
        _hoverPreview?.HidePreview();
    }

    private void HideDeckLoadPanel()
    {
        if (_deckLoadOpen)
        {
            _deckLoadOpen = false;
            PopupTransition.ClosePanel(_deckLoadPanel);
        }
        CloseDeckFilterPopups();
    }

    // ============================================================
    // 【2026-11-29 用户口径】卡组清单：来源 / 颜色筛选 + 删除 + 自绘提示弹窗
    //
    // 为什么弹窗不用 `AcceptDialog / ConfirmationDialog`：
    //   它们是 Window，默认**点外面不关闭**，而用户明确要求"点弹窗外＝关闭/取消"。
    //   自绘一个全屏遮罩 + 居中面板：遮罩层吃掉点击，命中点不在面板矩形内就关，
    //   删除确认这条路径直接等价于「取消」（什么都不做）。
    // ============================================================

    /// <summary>把现有滚动区包进 VBox，并在上面插一行筛选条（来源 / 颜色）。</summary>
    private void BuildDeckLoadChrome()
    {
        if (_deckLoadPanel == null) return;
        var scroll = _deckLoadPanel.GetNodeOrNull<ScrollContainer>("DeckLoadScroll");
        if (scroll == null) return;

        var col = new VBoxContainer { Name = "DeckLoadCol" };
        col.AddThemeConstantOverride("separation", 6);
        _deckLoadPanel.RemoveChild(scroll);
        _deckLoadPanel.AddChild(col);
        _deckLoadFilters = new SavedDeckFilters(FilterDeckLoadList);
        _deckLoadFilterBar = _deckLoadFilters.Bar;
        col.AddChild(_deckLoadFilterBar);
        // 🔴 VBox 里没有 ExpandFill 的兄弟会把剩余高度留空：滚动区必须吃满"面板高度 − 筛选条"，
        //    否则清单只剩筛选条下面那一小条（PanelContainer 直接装它时是自动铺满的，包一层后要显式给）。
        scroll.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        col.AddChild(scroll);
    }

    /// <summary>筛选下拉的弹窗是否打开着（打开时不能把清单面板收起来）。</summary>
    private bool IsDeckFilterPopupVisible()
    {
        if (_deckLoadFilters?.Color != null && GodotObject.IsInstanceValid(_deckLoadFilters.Color)
            && _deckLoadFilters.Color.GetPopup().Visible) return true;
        return false;
    }

    private void CloseDeckFilterPopups()
    {
        if (_deckLoadFilters?.Color != null && GodotObject.IsInstanceValid(_deckLoadFilters.Color))
            PopupTransition.Close(_deckLoadFilters.Color.GetPopup());
    }

    /// <summary>删除当前载入的卡组；云端与本地分别确认，内置卡组只读。</summary>
    private void OnDeleteDeck()
    {
        string path = ResolveDeckPathForDelete();
        if (string.IsNullOrEmpty(path))
        {
            ShowMessage("当前没有载入已保存的卡组。\n\n先点卡组名右侧的 ▾ 选一个卡组，再点「删除」。");
            return;
        }

        string name = DeckCatalog.DisplayName(path);
        if (DeckCatalog.IsCloudDeck(path))
        {
            ShowDeckConfirm("删除云端卡组",
                "确定从账号删除云端卡组「" + name + "」吗？\n\n"
                + "· 云端那份将从所有设备的云端清单移除\n"
                + "· 不会删除本地卡组\n"
                + "· 点击弹窗外面 = 取消",
                "确认", () => DeleteCloudDeck(path));
            return;
        }
        if (!DeckCatalog.IsUserDeck(path))
        {
            ShowMessage("「" + name + "」是随包内置卡组（只读），不能删除。\n\n"
                + "想改成自己的版本：先载入它，改个名字再点保存。");
            return;
        }

        ShowDeckConfirm("删除卡组",
            "确定删除卡组「" + name + "」吗？\n\n"
            + "· 本地文件会被删除，无法恢复\n"
            + "· 点击弹窗外面 = 取消",
            "确认", () => DeleteDeckFile(path));
    }

    /// <summary>删除目标：优先当前载入/保存过的路径；否则按输入框里的卡组名在清单里精确找一份。</summary>
    private string ResolveDeckPathForDelete()
    {
        if (!string.IsNullOrEmpty(_loadedDeckPath) && Godot.FileAccess.FileExists(_loadedDeckPath))
            return _loadedDeckPath;

        string name = WebSafeText.TrimAscii(_nameEdit != null ? _nameEdit.Text : "");
        if (name.Length == 0) return null;
        foreach (string p in DeckCatalog.ListDeckPaths())
            if (string.Equals(DeckCatalog.DisplayName(p), name, System.StringComparison.Ordinal))
                return p;
        return null;
    }

    private void DeleteCloudDeck(string path)
    {
        if (_cloudDeckDeletePending)
        {
            ShowMessage("正在等待云端删除结果，请稍候。");
            return;
        }

        OnlineClientPrefs.EnsureLoaded();
        LogDeckConnection("DeleteDeck", OnlineClientContext.Session);
        if (!HomeLoginPanel.IsLoggedIn)
        {
            ShowMessage("请回首页登录这份云端卡组所属的账号，再删除。");
            return;
        }

        WithCloudSession(_deckDeleteButton, "未发送删除请求。", session => SendCloudDelete(session, path));
    }

    // 浏览器刷新后 IndexedDB 保留账号和卡组，WebSocket 会话需要重新建立。
    private void WithCloudSession(Button button, string failure, System.Action<ClientSession> ready)
    {
        var session = OnlineClientContext.Session;
        if (session == null || !session.IsConnected)
        {
            CloudDeckSync.Cancel();
            OnlineClientContext.Disconnect();
            session = ClientSession.Connect(OnlineClientPrefs.LastHost, OnlineClientPrefs.LastPort,
                OnlineClientPrefs.LastName);
            OnlineClientContext.SetSession(session);
        }
        if (session.IsConnected && session.IsHelloAcked)
        {
            ready(session);
            return;
        }

        string login = OnlineClientPrefs.LoginName;
        var timeout = GetTree().CreateTimer(12);
        var save = GetNode<Button>("DeckPanel/DeckBar/SaveButton");
        bool saveDisabled = save.Disabled;
        save.Disabled = true;
        _deckDeleteButton.Disabled = true;
        string oldText = button.Text;
        button.Text = "连接中…";

        bool Finish()
        {
            session.OnLobbyResponse -= OnHello;
            session.OnDisconnected -= OnFailure;
            timeout.Timeout -= OnFailure;
            TreeExiting -= OnExit;
            if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return false;
            save.Disabled = saveDisabled;
            _deckDeleteButton.Disabled = false;
            button.Text = oldText;
            return ReferenceEquals(session, OnlineClientContext.Session);
        }

        void OnExit() => Finish();
        void OnFailure()
        {
            if (Finish()) ShowMessage(failure + "无法连接联机服务器，请检查网络和首页服务器地址后重试。");
        }

        void OnHello(LobbyResponse response)
        {
            if (response == null || string.IsNullOrEmpty(response.SessionId)) return;
            if (!Finish()) return;
            // Hello 会续签令牌，也可能退回游客。只允许原账号继续。
            if (!response.Ok || !session.IsHelloAcked || !session.IsConnected
                || response.Account?.HasPassword != true || response.Account.LoginName != login
                || OnlineClientPrefs.LoginName != login || !OnlineClientPrefs.AccountBound
                || string.IsNullOrEmpty(OnlineClientPrefs.AuthToken))
            {
                ShowMessage(failure + "未能恢复原账号，请回首页重新登录并同步卡组。");
                return;
            }
            ready(session);
        }

        session.OnLobbyResponse += OnHello;
        session.OnDisconnected += OnFailure;
        timeout.Timeout += OnFailure;
        TreeExiting += OnExit;
        if (session.LinkFailed || session.UnsupportedOnWeb) OnFailure();
    }

    private void SendCloudDelete(ClientSession session, string path)
    {
        var token = OnlineClientPrefs.AuthToken;
        if (!OnlineClientPrefs.AccountBound || string.IsNullOrEmpty(token))
        {
            ShowMessage("登录凭据已失效，请回首页重新登录后再删除。");
            return;
        }
        if (CloudDeckSync.Active)
        {
            ShowMessage("正在同步卡组，请等同步完成后再删除。");
            return;
        }

        string name = DeckCatalog.DisplayName(path);
        var request = new LobbyRequest
        {
            // 与保存共用 ClientSession.Send 的会话内序号，避免 Web 端重复请求被回放。
            Kind = LobbyRequestKind.DeleteDeck,
            DeckName = name,
        };
        var timeout = GetTree().CreateTimer(12);
        bool finished = false;
        _cloudDeckDeletePending = true;

        bool SameAccount() => ReferenceEquals(session, OnlineClientContext.Session)
            && OnlineClientPrefs.AccountBound
            && string.Equals(token, OnlineClientPrefs.AuthToken, System.StringComparison.Ordinal);
        bool CanUpdateView() => GodotObject.IsInstanceValid(this) && IsInsideTree();

        void Finish()
        {
            finished = true;
            session.OnLobbyResponse -= OnResponse;
            session.OnDisconnected -= OnUnconfirmed;
            timeout.Timeout -= OnUnconfirmed;
            _cloudDeckDeletePending = false;
        }

        void OnUnconfirmed()
        {
            if (finished) return;
            Finish();
            if (CanUpdateView())
                ShowMessage("没能确认云端删除结果。请重新连接并同步卡组后查看。");
        }

        void OnResponse(LobbyResponse response)
        {
            if (finished || string.IsNullOrEmpty(request.RequestId) || response?.RequestId != request.RequestId) return;
            GD.Print($"[DeckBuilder] DeleteDeck session={session.MySessionId} id={request.RequestId} ok={response.Ok} error={response.ErrorCode}");
            Finish();
            if (!SameAccount()) return;
            if (!response.Ok)
            {
                if (CanUpdateView())
                    ShowMessage(response.ErrorCode == LobbyErrorCode.DeckNotFound
                        ? "云端未找到这份卡组。请重新连接并同步，刷新云端清单。"
                        : "云端删除失败：" + (response.ErrorText ?? "服务器未确认删除。"));
                return;
            }

            // 服务端确认之后只移除这一份镜像；删除应答里的清单不带卡组内容。
            bool removed = CloudDeckCache.Remove(path);
            if (!CanUpdateView()) return;
            if (removed && string.Equals(_loadedDeckPath, path, System.StringComparison.Ordinal))
                _loadedDeckPath = null;
            RefreshDeckLoadList();
            ShowMessage(removed
                ? "云端卡组「" + name + "」已删除。本地卡组未改动。"
                : "云端卡组「" + name + "」已删除，但此设备的云端清单未能更新。请重新同步。");
        }

        session.OnLobbyResponse += OnResponse;
        session.OnDisconnected += OnUnconfirmed;
        timeout.Timeout += OnUnconfirmed;
        if (string.IsNullOrEmpty(session.Send(request))) OnUnconfirmed();
    }

    private void DeleteDeckFile(string path)
    {
        string name = DeckCatalog.DisplayName(path);
        var err = DirAccess.RemoveAbsolute(path);
        if (err != Error.Ok && err != Error.FileNotFound)
        {
            ShowMessage("删除失败：" + err + "\n\n如果用的是浏览器，请确认没有开无痕模式、且没有禁用本站的站点数据。");
            return;
        }
        DeckListLoader.FlushWebUserFs();
        DeckCatalog.InvalidateFacets();
        if (string.Equals(_loadedDeckPath, path, System.StringComparison.Ordinal)) _loadedDeckPath = null;
        RefreshDeckLoadList();
        GD.Print($"【DeckBuilder】已删除卡组：{path}");
        ShowMessage("卡组「" + name + "」已删除。");
    }

    /// <summary>只有一个"确认"按钮的提示框（点外面 = 关闭）。</summary>
    private void ShowDeckMessage(string title, string text) =>
        ShowDeckModal(title, text, "知道了", null, null, null);

    /// <summary>「确认 / 取消」双按钮框；点弹窗外面 = 取消（不执行任何动作）。</summary>
    private void ShowDeckConfirm(string title, string text, string okText, System.Action onOk) =>
        ShowDeckModal(title, text, okText, "取消", onOk, null);

    private void ShowDeckModal(string title, string text, string okText, string cancelText,
        System.Action onOk, System.Action onCancel)
    {
        CloseDeckModal();

        var root = new Control { Name = "DeckModal", Visible = false, MouseFilter = Control.MouseFilterEnum.Stop, ZIndex = 200 };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        root.MoveToFront();
        _deckModal = root;

        // 遮罩：视觉压暗；MouseFilter=Ignore 让点击落到 root 的 GuiInput（用来判断"点了面板外面"）
        var dim = new ColorRect
        {
            Color = new Color(0.08f, 0.11f, 0.16f, 0.42f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(dim);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(center);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(560f, 0f) };
        var sb = new StyleBoxFlat
        {
            BgColor = UITheme.Panel,
            BorderColor = UITheme.Border,
        };
        sb.SetBorderWidthAll(UITheme.PanelStroke);
        sb.SetCornerRadiusAll(10);
        sb.ContentMarginLeft = 18f;
        sb.ContentMarginRight = 18f;
        sb.ContentMarginTop = 14f;
        sb.ContentMarginBottom = 14f;
        panel.AddThemeStyleboxOverride("panel", sb);
        center.AddChild(panel);

        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 10);
        panel.AddChild(col);

        var titleLabel = new Label { Text = title };
        UITheme.ApplyTitle(titleLabel, 22);
        col.AddChild(titleLabel);

        var body = new Label
        {
            Text = text,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(520f, 0f),
        };
        UITheme.ApplyBody(body);
        body.AddThemeFontSizeOverride("font_size", 17);
        col.AddChild(body);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 8);
        col.AddChild(buttons);
        var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        spacer.MouseFilter = Control.MouseFilterEnum.Ignore;
        buttons.AddChild(spacer);

        if (!string.IsNullOrEmpty(cancelText))
        {
            var cancel = new Button { Text = cancelText, CustomMinimumSize = new Vector2(88f, 34f) };
            UITheme.ApplySecondaryButton(cancel, shellFeedback: true);
            cancel.Pressed += () =>
            {
                if (_deckModal != root) return;
                CloseDeckModal();
                onCancel?.Invoke();
            };
            buttons.AddChild(cancel);
        }

        var ok = new Button { Text = string.IsNullOrEmpty(okText) ? "确定" : okText, CustomMinimumSize = new Vector2(88f, 34f) };
        UITheme.ApplyPrimaryButton(ok, shellFeedback: true);
        ok.Pressed += () =>
        {
            if (_deckModal != root) return;
            CloseDeckModal();
            onOk?.Invoke();
        };
        buttons.AddChild(ok);

        // 点面板外面：有关闭按钮（带取消语义）就按取消走，否则直接关
        root.GuiInput += ev =>
        {
            if (_deckModal != root) return;
            if (ev is not InputEventMouseButton mb || !mb.Pressed) return;
            if (!GodotObject.IsInstanceValid(panel)) return;
            if (panel.GetGlobalRect().HasPoint(mb.GlobalPosition)) return;
            CloseDeckModal();
            onCancel?.Invoke();
        };
        PopupTransition.ShowPanel(root);
    }

    private void CloseDeckModal()
    {
        var panel = _deckModal;
        _deckModal = null;
        if (GodotObject.IsInstanceValid(panel))
        {
            panel.Name = "ClosingDeckModal";
            PopupTransition.ClosePanel(panel, free: true);
        }
    }


    // ============================================================
    // 卡池渲染 & 交互
    // ============================================================
    private void RefreshPoolView()
    {
        ulong __t0 = Time.GetTicksMsec();
        int __before = _poolList.GetChildCount();
        int token = ++_fillToken;     // 作废上一批未完成的渐进填充
        int ok = 0, fail = 0;

        ClearChildren(_poolList);
        _poolCounts.Clear();
        _poolList.AddThemeConstantOverride("separation", 8);
        // 行被整批重建：登记表里的旧键与"当前行"全部作废（节点换了身份，旧键永不再命中），
        // 并主动收浮层——旧行已被销毁，不会再有"指针离开"的机会。
        ResetRowHover(_poolList);
        _hoverPreview?.HidePreview();

        // 【筛选模式】秘社模式走独立的候选列表渲染（来源、加入规则都与卡牌不同）
        if (_councilMode)
        {
            RefreshCouncilPoolView();
            _lastRenderedPage = -1;          // 秘社列表与卡牌列表不同源，作废快照以免误判"结果未变"
            _lastPoolPaths.Clear();
            WebPerfParams.Summary($"deck.pool(council) total={Time.GetTicksMsec() - __t0}ms");
            return;
        }

        int total = _poolPaths.Count;
        int pageSize = PageSize;
        int pageCount = Mathf.Max(1, (total + pageSize - 1) / pageSize);
        if (_poolPage >= pageCount) _poolPage = pageCount - 1;
        if (_pageLabel != null) _pageLabel.Text = $"{_poolPage + 1} / {pageCount} · 共 {total} 张";
        _prevPage.Disabled = _poolPage == 0;
        _nextPage.Disabled = _poolPage + 1 >= pageCount;
        if (total == 0)
        {
            var empty = new Label { Text = "没有符合筛选条件的卡牌" };
            UITheme.ApplyBody(empty);
            _poolList.AddChild(empty);
        }

        // 【2026-10-12 Web 诊断开关 --wp-nocards】连卡牌面板都不建。
        // 用来判断首帧 abort 到底是不是卡牌面板（纹理 + 中文换行文本）引起的：
        // 加上这个开关后如果 DeckBuilder 能正常显示出来，就把范围锁死在卡牌面板内部。
        if (WebPerfParams.SkipPoolCards)
        {
            WebPerfParams.Summary("deck.pool 被 --wp-nocards 跳过（不建任何卡牌面板）");
            GD.Print("【DeckBuilder】--wp-nocards：已跳过卡牌面板构建");
            return;
        }

        // 只渲染当前页，避免一次性加载全部卡牌导致内存/显存爆掉闪退
        int start = _poolPage * pageSize;
        int end = Mathf.Min(start + pageSize, total);

        // 【性能埋点】把「加载模板数据 / 解析卡图路径 / 解码纹理 / 建节点」四件事分开计时，
        // 否则只知道"慢"，不知道慢在哪。见 Script/Web/WebPerfParams.cs。
        ulong dData = 0, dResolve = 0, dTex = 0, dNode = 0, texMax = 0;
        string texMaxPath = "";
        int texLoad = 0, texHit = 0, texPending = 0;
        // 【B2：渐进填充改成默认行为，2026-10-11】原先必须显式加 `--wp-prog` 才启用。
        // 现在默认就是「分帧填图」，只在显式 `--wp-sync`（或 E2 的 `--wp-notex`）时回到旧的同步加载。
        // 这样导出的包开箱即用，不必依赖实验开关。
        bool progressive = !WebPerfParams.ForceSync && !WebPerfParams.SkipTextures;
        var pending = new List<(string Path, TextureRect Target)>();

        for (int i = start; i < end; i++)
        {
            string path = _poolPaths[i];

            ulong s = Time.GetTicksMsec();
            var data = Script.IO.CardTemplateLookup.LoadPlayerByPath(path);
            dData += Time.GetTicksMsec() - s;

            Texture2D tex = null;
            string imgPath = null;
            if (data != null)
            {
                s = Time.GetTicksMsec();
                imgPath = CardUI.ResolveCardImagePath(data.UID);
                dResolve += Time.GetTicksMsec() - s;

                if (!string.IsNullOrEmpty(imgPath))
                {
                    if (_texCache.TryGetValue(imgPath, out tex))
                    {
                        texHit++;
                    }
                    else if (WebPerfParams.SkipTextures)
                    {
                        // 【实验 E2】?notex=1：完全不加载纹理，用来量「摘掉纹理后还剩多少耗时」
                    }
                    else if (progressive)
                    {
                        texPending++;                                   // 交给 FillTexturesProgressive 分帧填
                    }
                    else
                    {
                        s = Time.GetTicksMsec();
                        tex = CardArtStore.Get(imgPath);                 // 【A-2】统一入口
                        ulong dt = Time.GetTicksMsec() - s;
                        dTex += dt; texLoad++;
                        if (dt > texMax) { texMax = dt; texMaxPath = imgPath; }
                        if (dt > 50) WebPerfParams.Log($"slow-tex {dt}ms {imgPath}");
                        if (tex != null) _texCache[imgPath] = tex;      // 缓存，避免重复加载
                    }
                }
            }

            s = Time.GetTicksMsec();
            // 每张结果＝一张信息面板：卡图 + 结构化数据列 + 加入按钮
            var panel = BuildCardPanel(path, data, tex ?? CardBackPlaceholder(), out var thumb);
            _poolList.AddChild(panel);
            dNode += Time.GetTicksMsec() - s;

            if (tex == null && progressive && thumb != null && !string.IsNullOrEmpty(imgPath))
            {
                pending.Add((imgPath, thumb));
            }

            if (tex != null) ok++;
            else if (WebPerfParams.SkipTextures) { /* 故意不加载，不算失败 */ }
            else if (progressive) { /* 待分帧填充，不算失败 */ }
            else { fail++; GD.PrintErr($"【DeckBuilder】卡图加载失败: {data?.UID} ({path})"); }
        }

        WebPerfParams.Summary(
            $"deck.pool page={_poolPage + 1}/{pageCount} rows={end - start} "
            + $"data={dData}ms resolve={dResolve}ms tex={dTex}ms(load {texLoad}/hit {texHit}/pending {texPending}, 最慢 {texMax}ms) "
            + $"nodes={dNode}ms children {__before}->{_poolList.GetChildCount()} total={Time.GetTicksMsec() - __t0}ms");
        if (texMaxPath.Length > 0) WebPerfParams.Log($"最慢的一张：{texMaxPath}");

        if (pending.Count > 0) FillTexturesProgressive(token, pending);

        // 【2026-11-02】记录"这一屏是什么"，供 ApplyFilterFromUi 判断能否跳过下一次重绘
        _lastRenderedPage = _poolPage;
        _lastPoolPaths.Clear();
        _lastPoolPaths.AddRange(_poolPaths);

        GD.Print($"【DeckBuilder】刷新卡池（第 {_poolPage + 1} 页）完成：本页 {ok} 张 / 失败 {fail} 张，子节点数 {_poolList.GetChildCount()} / 总计 {total}");
    }

    /// <summary>
    /// 立即把旧行摘出容器再排队释放。
    /// 为什么不只 `QueueFree()`：它要到**帧末**才真正删除，在此之前旧行仍在树上参与布局与绘制；
    /// 同一帧内刷新多次就会重复付这份成本。先 `RemoveChild` 即刻停止布局，`QueueFree` 保证安全回收。
    /// </summary>
    private static void ClearChildren(Node container)
    {
        foreach (var child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.QueueFree();
        }
    }

    /// <summary>卡背占位图（渐进填充期间先贴它，避免行先空着）。懒加载，只尝试一次。</summary>
    private Texture2D CardBackPlaceholder()
    {
        if (!_cardBackTried)
        {
            _cardBackTried = true;
            _cardBackTex = ResourceLoader.Load<Texture2D>("res://Assets/CardBacks/card_back.jpg");
        }
        return _cardBackTex;
    }

    /// <summary>
    /// 【性能修复 B2】卡图渐进填充：每帧只同步加载一张纹理并贴到对应缩略图上，
    /// 每张之后让出主线程一帧，于是界面**立刻可交互**，不再出现「进界面整屏冻结十几秒」。
    ///
    /// 两个安全点：
    ///   1. `token != _fillToken` → 这次刷新已被翻页/重刷取代，立刻放弃（否则会往旧节点上贴图）；
    ///   2. 每帧检查 `IsInstanceValid`，节点已随场景释放就直接停。
    /// </summary>
    private async void FillTexturesProgressive(int token, List<(string Path, TextureRect Target)> pending)
    {
        var tree = GetTree();
        if (tree == null) return;

        ulong t0 = Time.GetTicksMsec();
        int done = 0, failed = 0, skipped = 0;
        ulong maxOne = 0;

        foreach (var item in pending)
        {
            if (token != _fillToken)
            {
                WebPerfParams.Log($"prog fill 被新批次取代（已填 {done} 张）");
                return;
            }
            if (!GodotObject.IsInstanceValid(item.Target)) { skipped++; continue; }

            _texCache.TryGetValue(item.Path, out var tex);
            if (tex == null)
            {
                ulong s = Time.GetTicksMsec();
                tex = CardArtStore.Get(item.Path);           // 【A-2】统一入口
                ulong dt = Time.GetTicksMsec() - s;
                if (dt > maxOne) maxOne = dt;
                if (tex != null) _texCache[item.Path] = tex;
                else if (OS.HasFeature("web"))
                {
                    // Web 上还没下到 ⇒ 交给 CardArtStore 到货后自己贴，别在这里算失败
                    BindDeckArt(item.Target, item.Path);
                }
                else failed++;
            }
            if (tex != null && GodotObject.IsInstanceValid(item.Target)) TaskCardPresentation.SetTexture(item.Target, tex);
            done++;

            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!GodotObject.IsInstanceValid(this)) return;
        }

        WebPerfParams.Summary(
            $"deck.prog fill 完成 {done} 张 / 失败 {failed} / 跳过已销毁 {skipped} / "
            + $"共 {Time.GetTicksMsec() - t0}ms（单张最慢 {maxOne}ms）");
    }

    /// <summary>
    /// 【筛选模式】秘社候选列表：卡图 + 秘社名 + 编号 + 「添加」按钮（点卡图同样生效）。
    /// 全秘社一次性展示（十余张，无需分页）；加入规则见 <see cref="SetCouncil"/>。
    /// </summary>
    private void RefreshCouncilPoolView()
    {
        int fail = 0;
        foreach (var path in _councilFilterPaths)
        {
            var data = Script.IO.CardTemplateLookup.LoadCouncilByPath(path);
            string imgPath = ResolveCouncilImagePath(data);
            Texture2D tex = null;
            if (!string.IsNullOrEmpty(imgPath))
            {
                if (!_texCache.TryGetValue(imgPath, out tex))
                {
                    // 【A-2】走 CardArtStore（与对局内共用同一份纹理缓存）
                    tex = CardArtStore.Get(imgPath);
                    if (tex != null) _texCache[imgPath] = tex;   // 与卡池共用缓存，避免重复加载
                }
            }
            // Web 上首次进来可能还在下（Get 返回 null 属"在途"而非"失败"），只在非 Web 报错。
            // 【2026-11-12 秘社数据批】`CardImagePath` 为空的秘社（BQ/CQ/JZ/WM 共 14 张）是**仓库里从来没有卡图**，
            // 属既定缺口（显示占位卡背），不是"加载失败"—— 按失败报会在构筑界面刷 14 条红字，
            // 且与 `CardArtWebpTests.KnownMissingCouncilArt` 的口径相反。只有"填了路径却取不到"才算失败。
            if (tex == null && !OS.HasFeature("web")
                && data != null && !string.IsNullOrEmpty(data.CardImagePath))
            {
                fail++;
                GD.PrintErr($"【DeckBuilder】秘社卡图加载失败: {data.UID} ({path})");
            }

            bool isCurrent = path == _workingCouncil;
            _poolList.AddChild(BuildCouncilPanel(path, data, tex, isCurrent, imgPath));
        }

        if (_pageLabel != null) _pageLabel.Text = $"共 {_councilFilterPaths.Count} 个秘社";
        GD.Print($"【DeckBuilder】刷新秘社候选：{_councilFilterPaths.Count} 个 / 加载失败 {fail} 张");
    }

    // ============================================================
    // 秘社展示面板（仅在勾选"秘社"时出现，UI 与玩家卡牌信息面板同一套）
    // ============================================================

    /// <summary>
    /// 秘社面板：与玩家卡牌面板完全同一风格（同一份 StyleBox 外框 + 100x140 卡图 + 数据列 + 操作按钮）。
    /// 三行布局：①秘社名 / 起始手牌数量　②颜色 / 组织　③编号。
    /// </summary>
    private PanelContainer BuildCouncilPanel(string path, CouncilCardData data, Texture2D tex, bool isCurrent,
        string imgPath = null)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", GetPoolRowStyle());

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        panel.AddChild(row);

        var thumb = MakeCardThumb(tex);
        // 【Web 首次进入】秘社候选同样要挂到货回调（否则这一行永远只有空框），见 BindDeckArt。
        if (tex == null) BindDeckArt(thumb, imgPath);
        thumb.GuiInput += (InputEvent e) =>   // 卡图可点击设为当前秘社
        {
            if (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
                SetCouncil(path);
        };
        row.AddChild(thumb);

        row.AddChild(BuildCouncilDetailColumn(path, data, isCurrent));

        var actBtn = new Button { Text = isCurrent ? "当前秘社" : "添加" };
        actBtn.Disabled = isCurrent;
        actBtn.CustomMinimumSize = new Vector2(56, 0);
        actBtn.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        UITheme.ApplySecondaryButton(actBtn, shellFeedback: true);
        actBtn.Pressed += () => SetCouncil(path);
        row.AddChild(actBtn);

        // 【2026-11-22】与玩家卡搜索结果同口径：整行热区、锚点取卡图（不只卡图那一小块能弹）
        AttachCardHover(panel, thumb, data, path);
        return panel;
    }

    /// <summary>
    /// 秘社数据列（固定三行）：
    /// ①秘社名（恒显示）｜起始手牌数量（恒显示）
    /// ②颜色（恒显示）｜组织（恒显示）
    /// ③编号（恒显示）
    /// 与玩家卡牌共用 <see cref="MakeInfoLine"/>，因此字号、配色、换行规则天然一致。
    /// </summary>
    private static VBoxContainer BuildCouncilDetailColumn(string path, CouncilCardData data, bool isCurrent)
    {
        var col = new VBoxContainer();
        col.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        col.AddThemeConstantOverride("separation", 2);

        // ① 秘社名｜起始手牌数量
        col.AddChild(MakeInfoLine(
            new List<string> { "秘社名：" + CouncilNameText(data, path), "起始手牌数量：" + StartingHandText(data) },
            isCurrent ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.92f, 0.72f),
            16));

        // ② 颜色（图标）｜组织（文字）—— 2026-11-20 颜色改图标；2026-12-01 棕图元补齐，仅图元缺失回落文字
        var line2 = MakeIconLine("颜色：", CouncilColorIcons(data), "棕（中立）");
        line2.AddChild(new Label
        {
            Text = "　｜　组织：" + CouncilOrganizationText(data),
            VerticalAlignment = VerticalAlignment.Center,
        });
        col.AddChild(line2);

        // ③ 编号
        col.AddChild(MakeTextLine("编号：" + CouncilUidText(data, path), new Color(0.75f, 0.75f, 0.8f)));

        return col;
    }

    private static string CouncilNameText(CouncilCardData data, string path)
    {
        var name = data?.CardName;
        return string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileNameWithoutExtension(path) : name.Trim();
    }

    private static string CouncilUidText(CouncilCardData data, string path)
    {
        var uid = data?.UID;
        return string.IsNullOrWhiteSpace(uid) ? System.IO.Path.GetFileNameWithoutExtension(path) : uid.Trim();
    }

    /// <summary>起始手牌数量：数据缺失时以卡表默认值 6 兜底。</summary>
    private static string StartingHandText(CouncilCardData data)
        => data == null ? "—" : data.StartingHandSize.ToString();

    /// <summary>秘社颜色：与玩家卡同样取自 Colors 枚举数组（无有效值时回落"棕（中立）"）。</summary>
    private static string CouncilColorText(CouncilCardData data)
        => data == null ? "—" : ColorsText(data.Colors);

    /// <summary>【2026-11-20；2026-12-01 棕补齐】秘社颜色图标序列：逐色取图元，仅脏值/图元缺失返回 null 由 MakeIconLine 回落文字。</summary>
    private static IEnumerable<Texture2D> CouncilColorIcons(CouncilCardData data)
    {
        if (data?.Colors == null) yield break;
        foreach (var c in data.Colors)
        {
            if (!System.Enum.IsDefined(typeof(CardColor), c)) continue;
            yield return DeckFilterIcons.ColorIcon(c);
        }
    }

    /// <summary>秘社组织（缺失时以"—"占位以保证三行结构完整）。</summary>
    private static string CouncilOrganizationText(CouncilCardData data)
        => string.IsNullOrWhiteSpace(data?.Organization) ? "—" : data.Organization.Trim();

    // ============================================================
    // 搜索结果的结构化信息面板（五行数据）
    // ============================================================

    /// <summary>卡片行外观资源（全局复用一份，避免每行重复创建主题资源）。</summary>
    private StyleBoxFlat GetPoolRowStyle()
    {
        if (_poolRowStyle != null) return _poolRowStyle;
        _poolRowStyle = new StyleBoxFlat
        {
            BgColor = new Color("#2d3b4a"),
            BorderColor = UITheme.Border,
            ContentMarginLeft = 6, ContentMarginTop = 4, ContentMarginRight = 6, ContentMarginBottom = 4,
        };
        _poolRowStyle.SetCornerRadiusAll(6);
        _poolRowStyle.SetBorderWidthAll(UITheme.PanelStroke);
        return _poolRowStyle;
    }

    /// <summary>
    /// 一张搜索结果面板：PanelContainer（边框+底色）内为「卡图 | 详细数据列 | 添加按钮」。
    /// 详细数据固定五行：<c>卡名/独有卡名</c>、<c>费用/颜色/魔法领域/组织</c>、<c>类别/子类别</c>、<c>能力图标</c>、<c>编号</c>。
    /// <paramref name="thumb"/> 回传卡图控件，供 <see cref="FillTexturesProgressive"/> 稍后（分帧）把真图贴上去。
    /// </summary>
    private PanelContainer BuildCardPanel(string path, PlayerCardData data, Texture2D tex, out TextureRect thumb)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", GetPoolRowStyle());

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        panel.AddChild(row);

        thumb = MakeCardThumb(tex, data);
        var thumbCtrl = thumb;               // `thumb` 是 out 参数，lambda 里捕不到 ⇒ 取个局部变量
        thumb.GuiInput += (InputEvent e) =>   // 卡图：左键加入 / 右键减一
        {
            if (e is not InputEventMouseButton mb || !mb.Pressed) return;
            if (mb.ButtonIndex == MouseButton.Left) { thumbCtrl.AcceptEvent(); AddCard(path, thumbCtrl); }
            else if (mb.ButtonIndex == MouseButton.Right) { thumbCtrl.AcceptEvent(); RemoveCard(path); }
        };
        row.AddChild(thumb);

        var count = new Label
        {
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        UITheme.ApplyBody(count);
        _poolCounts[path] = count;
        count.Text = $"已入组 {_workingCards.GetValueOrDefault(path)}";
        row.AddChild(BuildCardDetailColumn(path, data, count));
        var addBtn = new Button { Text = "添加", CustomMinimumSize = new Vector2(90, 0) };
        addBtn.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        UITheme.ApplySecondaryButton(addBtn, shellFeedback: true);
        addBtn.Pressed += () => AddCard(path, thumbCtrl);
        // 【2026-12-01 用户口径】TK 指示物仍可检索查看，但不能加入卡组：
        // 按钮显式置灰＋提示，避免"点了没反应"看起来像 bug；真正的拦截统一在 AddCard（所有入口唯一汇聚点）。
        if (IsTokenPoolPath(path))
        {
            addBtn.Disabled = true;
            addBtn.TooltipText = "指示物卡仅可检索，不可加入卡组";
            panel.TooltipText = "指示物卡仅可检索，不可加入卡组";
            panel.Modulate = new Color(0.72f, 0.72f, 0.72f, 1f);
        }
        row.AddChild(addBtn);

        // 【2026-11-20·用户口径】整行（不只卡图）都响应：**左键加入卡组 / 右键同编号 −1**。
        // 「减到 0 直接移出卡组」由 `RemoveCard` 承担（它本来就 `<= 0` 就整条删掉）。
        //
        // 必须 `AcceptEvent()`：`PanelContainer` 是行的父控件，缩略图那层的处理**不吞事件**时
        // 同一次点击会再冒泡到行上执行一遍（左键 +2、右键 −2）。先吞再改数据也顺带避开
        // "改数据会重建卡组板 ⇒ 节点被移出树，再 AcceptEvent 已是空操作"这个坑（与卡组板同款）。
        panel.GuiInput += (InputEvent e) =>
        {
            if (e is not InputEventMouseButton mb || !mb.Pressed) return;
            if (mb.ButtonIndex == MouseButton.Left) { panel.AcceptEvent(); AddCard(path, thumbCtrl); }
            else if (mb.ButtonIndex == MouseButton.Right) { panel.AcceptEvent(); RemoveCard(path); }
        };

        // 【2026-11-22·用户口径】悬浮预览挂在**整行**上（原先只挂卡图 ⇒ 鼠标停在文字列上什么都不弹）。
        // 锚点仍取卡图矩形：浮层紧贴卡图右侧（右侧放不下会自动翻到左边）。
        AttachCardHover(panel, thumbCtrl, data, path);
        return panel;
    }

    /// <summary>
    /// 详细数据列（固定五行，顺序写死在方法体内，保证所有卡牌格式一致）。
    /// 条件字段（独有卡名 / 魔法领域 / 子类别）取不到值时**整段不拼进文本**——不留占位符、不留空位；
    /// 每行内的字段各自带"键：值"，用分隔符隔开，既不合并也不错位。
    /// </summary>
    private static VBoxContainer BuildCardDetailColumn(string path, PlayerCardData data, Label count)
    {
        var col = new VBoxContainer();
        col.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        col.AddThemeConstantOverride("separation", 2);

        // ① 卡名（恒显示）｜独有卡名（仅当该卡确实拥有时显示）
        var f1 = new List<string> { "卡名：" + CardNameText(data, path) };
        if (!string.IsNullOrEmpty(data?.SubCardName))
            f1.Add("副卡名：" + data.SubCardName);
        if (HasUniqueField(data))
            f1.Add("独有卡名：" + data.UniqueField.Trim());
        col.AddChild(MakeInfoLine(f1, new Color(1f, 0.92f, 0.72f), 16));

        // ② 费用（恒显示）｜颜色（恒显示）｜魔法领域（仅当存在时显示）｜组织（仅当存在时显示，位于魔法领域右侧）
        var f2 = new List<string> { "费用：" + CostText(data), "颜色：" + ColorsText(data) };
        string domains = DomainsText(data);
        if (domains.Length > 0)
            f2.Add("魔法领域：" + domains);
        string org = OrganizationText(data);
        if (org.Length > 0)
            f2.Add("组织：" + org);
        col.AddChild(MakeInfoLine(f2));

        // ③ 类别（恒显示）｜子类别（仅当存在时显示）—— 短行，不参与 WordSmart 分词测量
        var f3 = new List<string> { "类别：" + CategoryText(data) };
        string subs = SubCategoriesText(data);
        if (subs.Length > 0)
            f3.Add("子类别：" + subs);
        col.AddChild(MakeInfoLine(f3, null, 0, wrap: false));

        // ④ 能力：固定顺序罗列，略去数值为 0 的项。
        var abilities = AbilityFields(data);
        if (abilities.Count > 0)
            col.AddChild(MakeTextLine("能力图标：" + string.Join("，", abilities), null, 0, wrap: false));

        var footer = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        footer.AddThemeConstantOverride("separation", 12);
        footer.AddChild(new Label
        {
            Text = "编号：" + UidText(data, path),
            Modulate = new Color(0.82f, 0.85f, 0.90f),
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        });
        footer.AddChild(count);
        col.AddChild(footer);

        return col;
    }

    /// <summary>
    /// 【2026-11-20】图标行：前缀文字 + 一组图标（中立等无图元项用文字兜底）。
    /// 供秘社详情颜色、统计条、忠诚条件行复用，保证"图标化"口径一致。
    /// </summary>
    /// <param name="prefix">行前缀，如"颜色："；空串表示不加。</param>
    /// <param name="fallback">全部图标缺失时显示的文字（如"棕（中立）"）。</param>
    private static HBoxContainer MakeIconLine(string prefix, IEnumerable<Texture2D> icons, string fallback = "")
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 3);
        row.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        if (!string.IsNullOrEmpty(prefix))
        {
            var lead = new Label { Text = prefix, VerticalAlignment = VerticalAlignment.Center };
            row.AddChild(lead);
        }
        int count = 0;
        foreach (var tex in icons)
        {
            if (tex == null) continue;
            row.AddChild(DeckFilterIcons.MakeRect(tex));
            count++;
        }
        if (count == 0 && !string.IsNullOrEmpty(fallback))
            row.AddChild(new Label { Text = fallback, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    /// <summary>信息面板中的一行：字段用分隔符隔开，宽度不足时整行换行（绝不截断丢失数据）。</summary>
    private static Label MakeInfoLine(List<string> fields, Color? modulate = null, int fontSize = 0, bool wrap = true)
        => MakeTextLine(string.Join("　｜　", fields), modulate, fontSize, wrap);

    /// <summary>
    /// 信息面板单行控件：横向填满剩余宽度、垂直居中，可按行指定颜色/字号。
    ///
    /// <paramref name="wrap"/> 为 false 时用 <see cref="TextServer.AutowrapMode.Arbitrary"/>（按字符换行）替代
    /// <see cref="TextServer.AutowrapMode.WordSmart"/>（按词智能换行）：
    /// WordSmart 每行都要做一次分词+断行测量，而卡池一页几百行、每行都是中文，
    /// 中文本来就可以任意字符处换行，用 Text 模式更便宜且视觉效果基本一致。
    /// 只对「几乎不会换行的短行」（类别/能力/编号）关掉，长行仍保留 WordSmart。
    /// </summary>
    private static Label MakeTextLine(string text, Color? modulate = null, int fontSize = 0, bool wrap = true)
    {
        var lb = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center };
        // 【2026-10-12 Web 诊断开关 --wp-nowrap】强制改用 Arbitrary（按字符换行）。
        // 怀疑点：WordSmart（按词智能换行）需要分词/断行，中文断行要走到 ICU 那条路径，
        // 而 Web 运行时正是所有全球化路径都会 abort。用开关一测即可确认。
        lb.AutowrapMode = (wrap && !WebPerfParams.NoWordWrap)
            ? TextServer.AutowrapMode.WordSmart
            : TextServer.AutowrapMode.Arbitrary;
        lb.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        lb.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        if (modulate.HasValue) lb.Modulate = modulate.Value;
        if (fontSize > 0) lb.AddThemeFontSizeOverride("font_size", fontSize);
        return lb;
    }

    private static string CardNameText(PlayerCardData data, string path)
    {
        var name = data?.CardName;
        return string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileNameWithoutExtension(path) : name.Trim();
    }

    private static string UidText(PlayerCardData data, string path)
    {
        var uid = data?.UID;
        return string.IsNullOrWhiteSpace(uid) ? System.IO.Path.GetFileNameWithoutExtension(path) : uid.Trim();
    }

    private static bool HasUniqueField(PlayerCardData data)
        => data != null && !string.IsNullOrWhiteSpace(data.UniqueField);

    /// <summary>费用：-1 表示该卡不可直接打出。</summary>
    private static string CostText(PlayerCardData data)
        => data == null ? "—" : (data.Cost < 0 ? "—（不可打出）" : data.Cost.ToString());

    /// <summary>颜色（恒显示；无有效值按默认棕色/中立兜底）。</summary>
    private static string ColorsText(PlayerCardData data)
        => data == null ? "棕（中立）" : ColorsText(data.Colors);

    /// <summary>秘社颜色：与玩家卡共用同一份枚举→中文映射，保证展示口径一致。</summary>
    private static string ColorsText(CouncilCardData data)
        => data == null ? "棕（中立）" : ColorsText(data.Colors);

    private static string ColorsText(System.Collections.Generic.IEnumerable<CardColor> colors)
    {
        var parts = new List<string>();
        if (colors != null)
            foreach (var c in colors)
            {
                if (!System.Enum.IsDefined(typeof(CardColor), c)) continue;   // 过滤脏数据（如哨兵值）
                var cn = ColorCn.TryGetValue(c, out var v) ? v : c.ToString();
                if (!parts.Contains(cn)) parts.Add(cn);
            }
        return parts.Count > 0 ? string.Join("、", parts) : "棕（中立）";
    }

    /// <summary>魔法领域；返回空串表示该卡无魔法领域，调用方据此整字段隐藏。</summary>
    private static string DomainsText(PlayerCardData data)
    {
        var parts = new List<string>();
        if (data?.MagicDomains != null)
            foreach (var d in data.MagicDomains)
            {
                // 注意：无领域的卡在 .tres 里可能被写成 -1 哨兵值，必须按合法枚举过滤，否则会显示成 "-1"
                if (!System.Enum.IsDefined(typeof(MagicDomain), d)) continue;
                var cn = DomainCn.TryGetValue(d, out var v) ? v : d.ToString();
                if (!parts.Contains(cn)) parts.Add(cn);
            }
        return string.Join("、", parts);
    }

    /// <summary>类别（按枚举定义顺序展开位掩码；跳过复合组合，避免同一身份重复列举）。</summary>
    private static string CategoryText(PlayerCardData data)
    {
        if (data == null) return "未知";
        var flag = data.CategoryFlag;
        if (flag == CardCategory.None) return "无";

        var parts = new List<string>();
        foreach (CardCategory v in System.Enum.GetValues(typeof(CardCategory)))
        {
            if (v == CardCategory.None) continue;
            if ((((int)v) & (((int)v) - 1)) != 0) continue;   // 单一位才能算"基础类别"，复合组合（如角色/附属）跳过
            if ((flag & v) == 0) continue;
            parts.Add(CategoryCn.TryGetValue(v, out var cn) ? cn : v.ToString());
        }
        return parts.Count > 0 ? string.Join("、", parts) : flag.ToString();
    }

    /// <summary>组织；返回空串表示该卡无组织，调用方据此整字段隐藏。</summary>
    private static string OrganizationText(PlayerCardData data)
    {
        var org = data?.Organization;
        return string.IsNullOrWhiteSpace(org) ? "" : org.Trim();
    }

    /// <summary>子类别；返回空串表示无子类别，调用方据此整字段隐藏。</summary>
    private static string SubCategoriesText(PlayerCardData data)
    {
        var parts = new List<string>();
        if (data?.SubCategories != null)
            foreach (var s in data.SubCategories)
                if (!string.IsNullOrWhiteSpace(s)) parts.Add(s.Trim());
        return string.Join("、", parts);
    }

    /// <summary>
    /// 能力项，固定顺序：调查 → 战斗 → 势力 → 先手调查 → 先手战斗 → 先手势力 → 防御。
    /// 数值为 0 的项不产出（防御 <c>&lt;=0</c> 视为无防御），其余项相对顺序不变。
    /// </summary>
    private static List<string> AbilityFields(PlayerCardData data)
    {
        var res = new List<string>();
        if (data == null) return res;

        AddAbility(res, "调查", data.Investigation);
        AddAbility(res, "战斗", data.Strength);
        AddAbility(res, "势力", data.Power);
        AddAbility(res, "先手调查", data.FirstStrikeInvestigation);
        AddAbility(res, "先手战斗", data.FirstStrikeStrength);
        AddAbility(res, "先手势力", data.FirstStrikePower);
        if (data.Defense > 0) res.Add($"防御 {data.Defense}");   // Defense<0＝无防御能力（卡表哨兵值）
        return res;
    }

    private static void AddAbility(List<string> sink, string name, int value)
    {
        if (value == 0) return;   // 零值能力项不显示
        sink.Add($"{name} {value}");
    }

    /// <summary>颜色枚举 → 中文名。</summary>
    private static readonly Dictionary<CardColor, string> ColorCn = new Dictionary<CardColor, string>
    {
        { CardColor.Brown, "棕" }, { CardColor.Yellow, "黄" }, { CardColor.White, "白" },
        { CardColor.Green, "绿" }, { CardColor.Gray, "灰" }, { CardColor.Purple, "紫" },
        { CardColor.Blue, "蓝" }, { CardColor.Black, "黑" }, { CardColor.Red, "红" },
    };

    /// <summary>领域枚举 → 中文名。</summary>
    private static readonly Dictionary<MagicDomain, string> DomainCn = new Dictionary<MagicDomain, string>
    {
        { MagicDomain.Mind, "心灵" }, { MagicDomain.Divine, "神圣" }, { MagicDomain.Star, "星空" },
        { MagicDomain.Death, "死亡" }, { MagicDomain.Blood, "鲜血" },
    };

    /// <summary>类别枚举（单一身份位）→ 中文名。</summary>
    private static readonly Dictionary<CardCategory, string> CategoryCn = new Dictionary<CardCategory, string>
    {
        { CardCategory.Character, "角色" }, { CardCategory.Sorcery, "事务" }, { CardCategory.Attachment, "附属" },
        { CardCategory.Quest, "任务" }, { CardCategory.Land, "地区" }, { CardCategory.Token, "指示物" },
    };

    /// <summary>统一卡图缩略控件（100x140，按宽度适配），卡池 / 秘社候选 / 卡组列表共用。</summary>
    private static TextureRect MakeCardThumb(Texture2D tex, PlayerCardData playerCard = null)
    {
        var tr = new TextureRect { Texture = tex };
        tr.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
        tr.ExpandMode = (TextureRect.ExpandModeEnum)1; // FitWidth：纹理按节点宽度缩放，否则按原始像素绘制导致过大
        tr.CustomMinimumSize = new Vector2(DeckThumbW, DeckThumbH);
        tr.Size = new Vector2(DeckThumbW, DeckThumbH);
        tr.SizeFlagsHorizontal = 0; // 不水平扩展填充，避免被容器拉伸
        if (playerCard?.IsTaskArea == true)
        {
            TaskCardPresentation.SetOrientation(tr, false);
            TaskCardPresentation.SetCost(tr, playerCard.Cost < 0 ? "—" : WebSafeText.Int(playerCard.Cost));
        }
        return tr;
    }

    /// <summary>
    /// 【Web 首次进入 · 2026-11-14】卡图"还在下载"时，把到货回调挂到节点上。
    ///
    /// 病根：Web 导出的卡图是**外置静态文件**（`art/`），进卡组编辑界面的那一刻必然还没下完，
    /// `CardArtStore.Get` 只能返回 null。原代码把 null 贴上去就结束了 ——
    /// 卡组板不会因为"图到了"自己重建，于是这一屏**永远**是空白：
    ///  · 鼠标悬浮能看整卡（悬浮走自己的请求，不受影响）⇒ 更像"只有卡组框坏了"；
    ///  · 退出重进立刻正常（此时图已在 `CardArtStore` 缓存里，`Get` 直接命中）。
    /// 卡池行有 `FillTexturesProgressive` 兜底，卡组板/秘社这几处一直没有，这次补齐。
    ///
    /// 顺手写回 `_texCache`：下一次重建（加/减一张卡都会重建）直接命中，不必再等一轮异步。
    /// </summary>
    private void BindDeckArt(TextureRect target, string imgPath)
    {
        if (target == null || string.IsNullOrEmpty(imgPath)) return;
        CardArtStore.Request(imgPath, t =>
        {
            if (t == null) return;                              // 取不到就保持占位，别在 UI 回调里抛
            if (!GodotObject.IsInstanceValid(this)) return;      // 界面已关闭：全局缓存里有图就够，别写死对象
            _texCache[imgPath] = t;
            if (!GodotObject.IsInstanceValid(target)) return;    // 节点已随重建/场景释放
            TaskCardPresentation.SetTexture(target, t);
        });
    }

    /// <summary>秘社卡图路径：优先 CouncilCardData.CardImagePath，缺失时回落到 UID 推断。</summary>
    private static string ResolveCouncilImagePath(CouncilCardData data)
    {
        if (data == null) return "";
        return string.IsNullOrEmpty(data.CardImagePath) ? CardUI.ResolveCardImagePath(data.UID) : data.CardImagePath;
    }

    /// <summary>
    /// 【秘社添加】把秘社放进卡组的**唯一入口**：卡组只保留一张秘社。
    /// 若已有秘社则直接覆盖（不叠加、不报错、不产生重复项），并重算构筑限制。
    /// </summary>
    private void SetCouncil(string path)
    {
        if (string.IsNullOrEmpty(path)) return;

        bool replaced = !string.IsNullOrEmpty(_workingCouncil) && _workingCouncil != path;
        _workingCouncil = path;

        RefreshDeckView();                        // 卡组侧展示 + 重算构筑限制
        if (_councilMode) RefreshPoolView();      // 刷新"当前秘社"标记
        GD.Print($"【DeckBuilder】{(replaced ? "覆盖" : "添加")}秘社：{System.IO.Path.GetFileNameWithoutExtension(path)}");
    }

    /// <summary>移除卡组中的秘社（可再次从秘社候选里选择添加）。</summary>
    private void ClearCouncil()
    {
        if (string.IsNullOrEmpty(_workingCouncil)) return;
        _workingCouncil = "";
        RefreshDeckView();
        if (_councilMode) RefreshPoolView();
        GD.Print("【DeckBuilder】已移除卡组秘社");
    }

    /// <param name="flyFrom">
    /// 【2026-11-22】左键来源控件（卡池行的卡图）。加入后从它飞到卡组框里该卡的新位置；
    /// null ⇒ 不播动画（卡组板自身的「＋」按钮不该从卡组里再飞一次）。
    /// </param>
    private void AddCard(string path, Control flyFrom = null)
    {
        // 【2026-12-01 用户口径】指示物卡（含全部 TK）只供检索查看，不进主牌组。
        // 五个入口（卡图/整行/添加按钮/卡组板左键/＋）都经过这里，一处拦截即全覆盖。
        if (DeckListLoader.IsIgnoredPlayerCardPath(path))
        {
            GD.Print("【DeckBuilder】指示物和转变面不可加入卡组：" + System.IO.Path.GetFileNameWithoutExtension(path));
            return;
        }
        if (_workingCards.ContainsKey(path))
            _workingCards[path]++;
        else
            _workingCards[path] = 1;
        RefreshDeckView();
        // 飞行期间不要留一张静止的整卡浮层盖在列表上（鼠标还在行上，但视线该跟着飞行的卡）
        _hoverPreview?.HidePreview();
        // 加入会重建卡池行：新行下一帧就会被轮询命中并重新弹浮层，正好压住飞行动画 ⇒ 静默一会儿
        _rowHoverMutePath = path;
        _rowHoverMuteUntilMs = Time.GetTicksMsec() + 700;
        GameSfx.Play(GameSfx.Move);
        PlayAddFly(flyFrom, path);
        GD.Print($"【DeckBuilder】加入卡 {System.IO.Path.GetFileNameWithoutExtension(path)}（共 {_workingCards[path]}）");
    }

    /// <summary>
    /// 【2026-11-22·用户口径】左键加入卡组时，造一张与卡组缩略图同尺寸的卡面，从卡池卡图位置
    /// **平滑飞到它在卡组框里的落点**。位移曲线直接复用 <see cref="CardFlyLayer"/>（游戏内同一套
    /// smoothstep + 抬升），不另写 Tween/插值，保证两个界面手感一致。
    ///
    /// 只做表现：卡组数据/节点在 <see cref="RefreshDeckView"/> 里已经加好，这里失败（卡图未到货、
    /// 来源节点已失效、距离过近）就静默跳过，绝不回滚数据。
    /// </summary>
    private void PlayAddFly(Control source, string path)
    {
        if (source == null || !GodotObject.IsInstanceValid(source) || !source.IsInsideTree()) return;
        if (_addFlyLayer == null || !GodotObject.IsInstanceValid(_addFlyLayer)) return;

        // 模板刚被 RebuildDeckBoard 载入过，直接复用，别再 Load 一次
        if (!_boardData.TryGetValue(path, out PlayerCardData data) || data == null)
            data = Script.IO.CardTemplateLookup.LoadPlayerByPath(path);
        if (data == null) return;
        string imgPath = CardUI.ResolveCardImagePath(data.UID);
        if (string.IsNullOrEmpty(imgPath)) return;

        // 与卡组板同一份纹理缓存：Web 首次进入若图还没到，就干脆不飞（不飞一张空白卡）
        if (!_texCache.TryGetValue(imgPath, out Texture2D tex) || tex == null)
            tex = CardArtStore.Get(imgPath);
        if (tex == null) return;

        var fly = new TextureRect
        {
            Texture = tex,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            CustomMinimumSize = new Vector2(DeckThumbW, DeckThumbH),
            Size = new Vector2(DeckThumbW, DeckThumbH),
        };
        _addFlyLayer.AddChild(fly);

        Vector2 from = source.GetGlobalRect().Position;
        Vector2 to = AddFlyTargetFor(path);
        // 朝向不变（正→正）⇒ CardFlyLayer 不会误播翻面/压扁曲线，只走位移 + 抬升。
        if (!_addFlyLayer.Adopt(fly, from, to, true, true, AddFlyDuration))
        {
            // 起点/终点几乎重合（ShouldFly 拒绝）：别让它在 (0,0) 闪一帧再消失
            fly.Visible = false;
            fly.QueueFree();
        }
    }

    /// <summary>落点＝该卡在重建后的卡组板里的组节点位置，并**钳进卡组框可视区**（滚动出界的组取框中心）。</summary>
    private Vector2 AddFlyTargetFor(string path)
    {
        var cardSize = new Vector2(DeckThumbW, DeckThumbH);
        Rect2 view = _deckScroll != null ? _deckScroll.GetGlobalRect() : new Rect2();

        // 取**最后一组**同名卡：刚加的那一张就在这组的最后一张（>50 张会切组）。
        // 落点取该张卡的左上角（完整露出的那张），而不是组顶 —— 否则看起来像"落到别的卡上"。
        Control target = null;
        DeckBoardLayout.DeckBoardGroup targetGroup = null;
        for (int i = 0; i < _groupNodes.Count; i++)
        {
            if (!string.Equals(_groupNodes[i].Group.TemplatePath, path, System.StringComparison.Ordinal)) continue;
            Control node = _groupNodes[i].Node;
            if (node == null || !GodotObject.IsInstanceValid(node)) continue;
            target = node;
            targetGroup = _groupNodes[i].Group;
        }
        if (target == null || targetGroup == null)
            return ComputeAddFlyTarget(new Rect2(), view, cardSize);

        float offsetY = Mathf.Max(0f, (targetGroup.Count - 1) * targetGroup.Offset);
        var slot = new Rect2(target.GlobalPosition + new Vector2(0f, offsetY), cardSize);
        return ComputeAddFlyTarget(slot, view, cardSize);
    }

    /// <summary>
    /// 纯函数（可直接 headless 断言）：把落点钳进卡组框可视矩形；没有组矩形（找不到该卡）
    /// 时取可视区中心。`viewRect` 为零时原样返回其左上角（调用方异常状态下的兜底）。
    /// </summary>
    internal static Vector2 ComputeAddFlyTarget(Rect2 groupRect, Rect2 viewRect, Vector2 cardSize)
    {
        float minX = viewRect.Position.X;
        float minY = viewRect.Position.Y;
        float maxX = Mathf.Max(minX, viewRect.End.X - cardSize.X);
        float maxY = Mathf.Max(minY, viewRect.End.Y - cardSize.Y);

        if (groupRect.Size.X <= 0.5f || groupRect.Size.Y <= 0.5f)
            return new Vector2((minX + maxX) * 0.5f, (minY + maxY) * 0.5f);

        return new Vector2(
            Mathf.Clamp(groupRect.Position.X, minX, maxX),
            Mathf.Clamp(groupRect.Position.Y, minY, maxY));
    }

    private void RemoveCard(string path)
    {
        if (!_workingCards.ContainsKey(path)) return;
        GameSfx.Play(GameSfx.Draw);
        _workingCards[path]--;
        if (_workingCards[path] <= 0) _workingCards.Remove(path);
        RefreshDeckView();
    }

    // ============================================================
    // 【2026-10-17 卡组框重做】卡组板：秘社信息条 / 排序下拉 / 换列装箱 / 悬浮
    // ============================================================

    /// <summary>秘社缩略卡图高度（信息带 112px，留 6px 上下边距）。</summary>
    private const float CouncilThumbH = 100f;
    /// <summary>秘社缩略卡图宽度（卡面 5:7，100 → 71）。</summary>
    private const float CouncilThumbW = 71f;

    /// <summary>
    /// 秘社信息条（**卡组框之外**，挂在 `DeckPanel/InfoPanel/CouncilSlot`）。
    /// 独立于 <see cref="_workingCards"/>、不计入卡牌总数：秘社只有一张、无份数，
    /// 增删语义也与玩家卡不同（<see cref="SetCouncil"/> / <see cref="ClearCouncil"/>），
    /// 故不参与卡组板的排序与换列。内容：卡图 + 秘社名 + 移除按钮。
    ///
    /// 【2026-10-17 修复】原来这里还显示"编号"，编号一换行就把"✕ 移除秘社"顶到信息带之外、
    /// 压到下面的排序按钮上。现按用户口径处理：
    ///   · **去掉编号显示**；
    ///   · **移除按钮的下边缘与秘社卡图的下边缘对齐** —— 卡图固定 <see cref="CouncilThumbH"/> 高，
    ///     右侧竖列同样钉成这个高度（`SizeFlagsVertical=ShrinkBegin` + `CustomMinimumSize.Y`），
    ///     中间塞一个可扩展的空条把按钮压到底部，于是两者底边恒等，与名字几行无关。
    /// </summary>
    private void BuildCouncilInfoStrip()
    {
        var slot = GetNodeOrNull<Control>("DeckPanel/InfoPanel/CouncilSlot");
        if (slot == null) return;
        ResetRowHover(slot);      // 秘社卡图会重建：旧卡图的登记作废（别拿已释放的锚点算矩形）
        ClearChildren(slot);
        if (string.IsNullOrEmpty(_workingCouncil)) return;

        var data = Script.IO.CardTemplateLookup.LoadCouncilByPath(_workingCouncil);
        string imgPath = ResolveCouncilImagePath(data);
        Texture2D tex = null;
        if (!string.IsNullOrEmpty(imgPath) && !_texCache.TryGetValue(imgPath, out tex))
        {
            tex = CardArtStore.Get(imgPath);                // 【A-2】统一入口
            if (tex != null) _texCache[imgPath] = tex;      // 与卡池/卡组共用缓存
        }
        if (tex == null && !OS.HasFeature("web"))
            GD.PrintErr($"【DeckBuilder】卡组秘社卡图加载失败: {_workingCouncil}");

        // 缩略卡图（71×100，塞进信息带；悬浮看整卡）—— 它就是"下方边缘"的基准
        var thumb = new TextureRect
        {
            Texture = tex,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            ExpandMode = (TextureRect.ExpandModeEnum)1,     // FitWidth
            CustomMinimumSize = new Vector2(CouncilThumbW, CouncilThumbH),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
        };
        AttachCardHover(thumb, thumb, data, _workingCouncil);
        if (tex == null) BindDeckArt(thumb, imgPath);   // 【Web 首次进入】见 BindDeckArt
        slot.AddChild(thumb);

        // 右侧竖列：高度恒等于卡图高度（ShrinkBegin 保持最小高度并顶端对齐，不被 HBox 拉满 112）
        var col = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
            CustomMinimumSize = new Vector2(0f, CouncilThumbH),
        };
        col.AddThemeConstantOverride("separation", 2);

        string councilName = string.IsNullOrEmpty(data?.CardName)
            ? System.IO.Path.GetFileNameWithoutExtension(_workingCouncil)
            : data.CardName;
        var name = new Label
        {
            Text = "【秘社】" + councilName,
            // 短标签用按字符换行，避开 WordSmart 的分词测量（见 MakeTextLine 注释）
            AutowrapMode = TextServer.AutowrapMode.Arbitrary,
            // 最多两行：名字再长也不会把下面的按钮挤出信息带（同 112px 高度内的硬保护）
            MaxLinesVisible = 2,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
            Modulate = new Color(0.55f, 0.95f, 0.55f),
        };
        col.AddChild(name);

        if (!string.IsNullOrEmpty(data?.SubCardName))
            col.AddChild(MakeInfoLine(new List<string> { "副卡名：" + data.SubCardName }));

        // 可扩展空条：吃掉"卡图高度 − 名字 − 按钮"的余量，把按钮压到列底 = 卡图下边缘
        col.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });

        var remove = new Button
        {
            Text = "✕ 移除秘社",
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkEnd,
        };
        UITheme.ApplyCompactButton(remove);
        remove.Pressed += ClearCouncil;
        col.AddChild(remove);

        slot.AddChild(col);
    }

    /// <summary>
    /// 悬浮预览接线（卡池行 / 秘社候选行 / 秘社条卡图共用）。只做**登记**，实际显隐由
    /// <see cref="TickRowHover"/> 每帧按"鼠标下最顶层控件"解析（原因见 `_rowHoverAreas` 的注释）。
    /// </summary>
    private void AttachCardHover(Control hoverArea, Control anchor, BaseCardData data, string path = null)
    {
        if (hoverArea == null || data == null) return;
        // 行本来就要吃鼠标（左键加入 / 右键 −1 走 GuiInput），这里只是保证它不会被判成 Ignore
        hoverArea.MouseFilter = Control.MouseFilterEnum.Stop;
        _rowHoverAreas[hoverArea] = new RowHoverEntry(anchor, data, path);
    }

    /// <summary>每帧推进"整行悬浮预览"。必须在 <see cref="UpdateDeckHover"/> 之前调用（两者共用同一浮层）。</summary>
    private void TickRowHover()
        => TickRowHoverAt(GetViewport()?.GuiGetHoveredControl());

    /// <summary>
    /// 同上，鼠标下的控件显式传入（headless 拿不到真实 hover，测试直接喂行节点）。
    /// </summary>
    internal void TickRowHoverAt(Control hovered)
    {
        if (_rowHoverAreas.Count == 0)
        {
            _rowHoverActive = null;
            return;
        }

        PruneRowHoverAreas();

        // 从最顶层控件向上溯：命中登记表即为"鼠标在这一行里"（子控件/按钮都算）
        Control row = null;
        for (Node n = hovered; n != null; n = n.GetParent())
        {
            if (n is Control c && _rowHoverAreas.ContainsKey(c)) { row = c; break; }
            if (ReferenceEquals(n, this)) break;
        }

        if (ReferenceEquals(row, _rowHoverActive) &&
            (row == null || _hoverPreview == null || _hoverPreview.ClickPinned ||
             ReferenceEquals(_hoverPreview.CurrentOwner, row))) return;   // 行没变：浮层状态交给它自己（别每帧重弹）
        _rowHoverActive = row;

        if (row == null)
        {
            _rowHoverMutePath = null;      // 指针离开所有行 ⇒ "刚加入"的静默一并解除
            if (_hoverPreview?.ClickPinned != true) _hoverPreview?.HidePreview();
            return;
        }

        // 刚点过"加入"的同一张卡：新行会被立刻命中，此时弹浮层会压住飞行动画。
        // 只静默这一张（鼠标移到别的卡照常弹），超时自动失效。
        if (!string.IsNullOrEmpty(_rowHoverMutePath) && Time.GetTicksMsec() < _rowHoverMuteUntilMs
            && _rowHoverAreas.TryGetValue(row, out var muteEntry) && muteEntry.Data != null
            && string.Equals(muteEntry.Path, _rowHoverMutePath, System.StringComparison.Ordinal))
            return;

        _rowHoverMutePath = null;
        ShowRowHover(row);
    }

    /// <summary>按登记的行弹浮层：锚点取卡图矩形（卡图尺寸变了浮层也不会偏）。</summary>
    private void ShowRowHover(Control row)
    {
        if (_hoverPreview == null || row == null) return;
        if (!_rowHoverAreas.TryGetValue(row, out var entry) || entry.Data == null) return;
        Rect2 rect = entry.Anchor != null && GodotObject.IsInstanceValid(entry.Anchor)
            ? entry.Anchor.GetGlobalRect()
            : row.GetGlobalRect();
        // 浮层按"卡右侧优先、贴边转左"定位（见 CardHoverPreview.PositionFrame）
        _hoverPreview.ShowFor(entry.Data, rect, row, PreviewSide.Right);
    }

    /// <summary>
    /// 清掉已释放/已离树的行（行是整批重建的，`QueueFree` 到帧末才真放，登记表会留旧键）。
    /// 只在表变大时才扫，正常规模（几十行）零开销。
    /// </summary>
    private void PruneRowHoverAreas()
    {
        if (_rowHoverAreas.Count < 64) return;
        var dead = new List<Control>();
        foreach (var kv in _rowHoverAreas)
            if (kv.Key == null || !GodotObject.IsInstanceValid(kv.Key) || !kv.Key.IsInsideTree()) dead.Add(kv.Key);
        for (int i = 0; i < dead.Count; i++) _rowHoverAreas.Remove(dead[i]);
    }

    /// <summary>
    /// 某个容器下的行被整批重建：把这些行的登记与"当前行"作废（节点换了身份，旧键永不再命中）。
    /// 不整表 `Clear()`——秘社条的卡图登记在别的容器下，跟着清会连带丢掉它的悬浮。
    /// </summary>
    private void ResetRowHover(Node rebuiltRoot = null)
    {
        _rowHoverActive = null;
        if (rebuiltRoot == null || _rowHoverAreas.Count == 0) return;

        var dead = new List<Control>();
        foreach (var kv in _rowHoverAreas)
        {
            if (kv.Key == null || !GodotObject.IsInstanceValid(kv.Key)) { dead.Add(kv.Key); continue; }
            if (ReferenceEquals(kv.Key, rebuiltRoot) || rebuiltRoot.IsAncestorOf(kv.Key)) dead.Add(kv.Key);
        }
        for (int i = 0; i < dead.Count; i++) _rowHoverAreas.Remove(dead[i]);
    }

    /// <summary>
    /// 卡组板浮层与卡池行浮层共用同一个 `CardHoverPreview`：鼠标在卡池面板里时，
    /// <see cref="UpdateDeckHover"/> 只该收掉**卡组板**的浮层。若卡池行正弹着（`rowHoverActive`），
    /// 一刀切 `HidePreview()` 会把它每帧关掉——这正是"整行悬浮完全没有显示"的根因。
    /// 抽成纯函数是为了能直接断言这张真值表。
    /// </summary>
    internal static bool ShouldHideDeckHover(bool pointerInPoolPanel, bool rowHoverActive)
        => pointerInPoolPanel && !rowHoverActive;

    /// <summary>
    /// 【2026-10-17】卡组板的外框装配（运行期创建，沿用 <see cref="BuildRestrictionPanel"/> 的惯例）：
    ///   · 卡组框：竖向不滚、内建横条隐藏（`ShowNever` 只隐藏显示、保留滚动能力）；
    ///   · 框外横滑条：与内建条双向同步，**仅内容横向溢出时显示**；
    ///   · 排序优先级下拉；
    ///   · 本场景专用的悬浮浮层（挂在根节点最后 ⇒ 画在最上层）。
    /// </summary>
    private void BuildDeckBoardChrome()
    {
        if (_deckScroll != null)
        {
            _deckScroll.VerticalScrollMode = ScrollContainer.ScrollMode.Disabled;
            // ShowNever：横条不显示但仍可滚动；显示交给框外的 _deckHBar
            _deckScroll.HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever;
        }

        _deckHBar = GetNodeOrNull<HScrollBar>("DeckPanel/DeckHBar");
        if (_deckHBar != null)
        {
            _deckHBar.Visible = false;      // 内容没溢出前不占位、不显示
            _deckHBar.ValueChanged += OnDeckHBarValueChanged;
        }

        var sortBar = GetNodeOrNull<Control>("DeckPanel/SortBar");
        if (sortBar != null)
        {
            // 【2026-10-17】排序改为**一个按钮点一下就切换**（原来是 OptionButton 下拉）：
            // 【2026-11-20】从"两态来回切"升级成**三态循环**：费用优先 → 颜色优先 → 种类优先 → 费用优先…
            _sortModeButton = new Button
            {
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
                CustomMinimumSize = new Vector2(150, 0),
                TooltipText = "点击切换排序（费用优先 → 颜色优先 → 种类优先，循环）",
            };
            UITheme.ApplyCompactButton(_sortModeButton);
            _sortModeButton.Pressed += OnSortModeButtonPressed;
            UpdateSortModeButtonText();
            sortBar.AddChild(_sortModeButton);

            var hint = new Label
            {
                Text = "（左键 +1 ｜ 右键 -1 ｜ 悬浮看整卡）",
                VerticalAlignment = VerticalAlignment.Center,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                HorizontalAlignment = HorizontalAlignment.Right,
                Modulate = new Color(0.7f, 0.72f, 0.78f),
            };
            hint.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
            sortBar.AddChild(hint);
        }

        // 【2026-11-22】加入卡组的飞行层：绝对层 430（与游戏内同一档），只做表现、不吃输入。
        // 必须先于悬浮浮层创建/入树：浮层取 830，飞行途中若有卡面浮层在显示，不该被飞行卡盖住。
        _addFlyLayer = new CardFlyLayer { Name = "CardAddFlyLayer" };
        AddChild(_addFlyLayer);

        // 本场景专用浮层：DeckBuilder 是独立场景且不是 Window，CardPreviewBus 的全局浮层此时为空
        // （战场视图进场时 Attach、离场时 Detach），故不能走总线，直接持有一个本地实例。
        // 【2026-11-22】显式抬到 Layers.CardHoverPreview(830)：本场景里还有飞行层(430)与卡组载入面板(60)，
        // 只靠"最后添加"的兄弟顺序会被 z_index 更高的节点盖住。
        _hoverPreview = new CardHoverPreview
        {
            Name = "CardHoverPreview",
            ZAsRelative = false,
            ZIndex = Layers.CardHoverPreview,
        };
        _hoverPreview.CanPreviewOverride = _ => true;
        AddChild(_hoverPreview);
    }

    /// <summary>
    /// 【2026-10-17 起】排序优先级**按钮切换**；【2026-11-20】改成三态循环：
    /// 费用优先 → 颜色优先 → 种类优先 → 回费用优先。只重排卡组板，不重扫卡池；
    /// 按钮文字随当前模式更新，界面上直接看得到现在的优先级。
    /// </summary>
    private void OnSortModeButtonPressed()
    {
        _sortMode = NextSortMode(_sortMode);
        UpdateSortModeButtonText();
        RebuildDeckBoard();
    }

    /// <summary>三态循环的唯一真源（守门直接调它，不用模拟点按钮）。</summary>
    public static DeckBoardLayout.DeckSortMode NextSortMode(DeckBoardLayout.DeckSortMode cur)
    {
        switch (cur)
        {
            case DeckBoardLayout.DeckSortMode.CostFirst: return DeckBoardLayout.DeckSortMode.ColorFirst;
            case DeckBoardLayout.DeckSortMode.ColorFirst: return DeckBoardLayout.DeckSortMode.CategoryFirst;
            default: return DeckBoardLayout.DeckSortMode.CostFirst;
        }
    }

    /// <summary>按钮文字＝当前优先级（费用优先 = 高费在前；颜色优先 = 按颜色枚举升序；种类优先 = 角色→附属→事务）。</summary>
    private void UpdateSortModeButtonText()
    {
        if (_sortModeButton == null) return;
        switch (_sortMode)
        {
            case DeckBoardLayout.DeckSortMode.ColorFirst:
                _sortModeButton.Text = "排序：颜色优先";
                break;
            case DeckBoardLayout.DeckSortMode.CategoryFirst:
                _sortModeButton.Text = "排序：种类优先";
                break;
            default:
                _sortModeButton.Text = "排序：费用优先";
                break;
        }
    }

    /// <summary>视口尺寸变化（窗口缩放 / Web 画布变化）→ 重新量列高并重排。</summary>
    private void OnViewportResized()
    {
        Callable.From(RecomputeDeckLayout).CallDeferred();
    }

    /// <summary>
    /// 量取"列高 = 卡组框可视高度"后重排。必须等首帧布局完成（此时 `Size` 才有真实像素），
    /// 早于此会拿到 0 —— 与 `ReflowPoolTop` 同一套首帧后处理惯例。
    /// </summary>
    private void RecomputeDeckLayout()
    {
        if (_deckScroll == null || _deckBoard == null) return;

        float h = _deckScroll.Size.Y;
        if (h <= 1f)
        {
            // 布局尚未完成：下一帧再试（限次，避免场景异常时无限重试）
            if (_layoutRetry++ < 20) Callable.From(RecomputeDeckLayout).CallDeferred();
            return;
        }
        _layoutRetry = 0;

        float newH = Mathf.Max(h, DeckThumbH);   // 钳制：列高不得小于缩略图高
        if (_boardBuilt && Mathf.Abs(newH - _columnH) < 0.5f) return;   // 列高没变就不重建
        _columnH = newH;
        RebuildDeckBoard();
        GD.Print($"【DeckBuilder】卡组框重排：列高 {WebSafeText.Int((int)_columnH)}px / 组 {_groupNodes.Count} 个");
    }

    /// <summary>
    /// 重建卡组板：组装排序输入 → 算法层算出每个"同名组"的列号/Y/错位步长 → 建节点绝对定位。
    /// 取代原来"每个卡种一行 HBox（卡图 + xN + - + +）"的纵向列表。
    /// </summary>
    private void RebuildDeckBoard()
    {
        if (_deckBoard == null) return;
        ulong __t0 = Time.GetTicksMsec();
        if (_columnH <= 1f) _columnH = DeckThumbH;   // 首帧前兜底

        // ① 组装排序/分组输入（同时缓存模板数据供悬浮使用）
        _boardData.Clear();
        var cards = new List<DeckBoardLayout.DeckBoardCard>();
        int total = 0, fail = 0;
        foreach (var kv in _workingCards)
        {
            total += kv.Value;
            var data = Script.IO.CardTemplateLookup.LoadPlayerByPath(kv.Key);
            if (data == null) { fail++; continue; }
            _boardData[kv.Key] = data;
            cards.Add(new DeckBoardLayout.DeckBoardCard
            {
                TemplatePath = kv.Key,
                CardName = data.CardName ?? "",
                Uid = data.UID ?? "",
                Cost = data.Cost,
                ColorKey = ColorKeyOf(data),
                CategoryFlag = (int)data.CategoryFlag,   // 【2026-11-20】「按种类」排序用
                IsCoreCharacter = CoreDeckRule.IsCoreCharacter(data),
                Count = kv.Value,
            });
        }

        // ② 排序 → 分组（50 张切分）→ 换列装箱（含压缩）
        var p = new DeckBoardLayout.DeckBoardParams
        {
            CardW = DeckThumbW,
            CardH = DeckThumbH,
            ColumnW = DeckColumnW,
            ColumnH = _columnH,
            Offset0 = DeckOffset0,
            GroupGap = DeckGroupGap,
            MaxPerGroup = DeckMaxPerGroup,
            Mode = _sortMode,
        };
        var result = DeckBoardLayout.Compute(cards, p);

        // ③ 重建节点
        ClearChildren(_deckBoard);
        _groupNodes.Clear();
        _hoverGroupNode = null;
        if (_hoverPreview != null) _hoverPreview.HidePreview();

        foreach (var g in result.Groups)
        {
            var node = BuildDeckGroupNode(g);
            _deckBoard.AddChild(node);
            _groupNodes.Add((g, node));
        }

        // ④ 板内容尺寸（决定 ScrollContainer 的横向滚动范围）
        var contentSize = new Vector2(result.ContentWidth, _columnH);
        _deckBoard.CustomMinimumSize = contentSize;
        _deckBoard.Size = contentSize;
        _boardBuilt = true;

        WebPerfParams.Summary(
            $"deck.board groups={result.Groups.Count} cols={result.ColumnCount} "
            + $"cards={total} contentW={WebSafeText.Int((int)result.ContentWidth)} "
            + $"colH={WebSafeText.Int((int)_columnH)} total={Time.GetTicksMsec() - __t0}ms");
    }

    /// <summary>
    /// 一个"同名组"的节点：一个普通 Control（接收点击/悬浮），内部 N 张卡按 `offset` 纵向错位。
    ///
    /// 层级：子节点按 i 升序添加 ⇒ 越靠下越后画 ⇒ **Y 越靠下层级越高**；
    /// 于是最下方那张完整显示，上方每张只露出顶部 `offset` 像素（正好是卡图标题栏的卡名）。
    /// 命中的合理性：组内所有卡图与角标都是 `MouseFilter=Ignore`，指针落在组矩形任意位置都命中组节点；
    /// 同名组里 N 张是同一张卡，所以"点哪儿都是加/删一张同名卡"，语义一致。
    /// </summary>
    private Control BuildDeckGroupNode(DeckBoardLayout.DeckBoardGroup g)
    {
        float cardW = DeckThumbW;
        float groupH = Mathf.Max(g.GroupHeight, 1f);

        var node = new Control
        {
            Name = "G_" + (string.IsNullOrEmpty(g.Uid) ? "x" : g.Uid),
            Position = new Vector2(g.Column * DeckColumnW, g.StartY),
            CustomMinimumSize = new Vector2(cardW, groupH),
            Size = new Vector2(cardW, groupH),
            // Pass：本节点不处理的输入（滚轮等）继续冒泡给 ScrollContainer，
            // 否则鼠标停在卡上时卡组框滚不动（Stop 会把事件吞掉）。
            MouseFilter = Control.MouseFilterEnum.Pass,
        };

        // 卡图（与卡池共用 _texCache，避免点一次 + 就把整个卡组重载一遍）
        Texture2D tex = null;
        string imgPath = CardUI.ResolveCardImagePath(g.Uid);
        if (!string.IsNullOrEmpty(imgPath))
        {
            if (!_texCache.TryGetValue(imgPath, out tex))
            {
                tex = CardArtStore.Get(imgPath);             // 【A-2】统一入口
                if (tex != null) _texCache[imgPath] = tex;
            }
            if (tex == null && !OS.HasFeature("web"))
                GD.PrintErr($"【DeckBuilder】卡组卡图加载失败: {g.TemplatePath}");
        }

        for (int i = 0; i < g.Count; i++)
        {
            var card = MakeCardThumb(tex, _boardData.GetValueOrDefault(g.TemplatePath));
            card.Position = new Vector2(0f, i * g.Offset);
            card.MouseFilter = Control.MouseFilterEnum.Ignore;   // 事件统一由组节点收
            node.AddChild(card);
            // 【Web 首次进入 · 2026-11-14】卡图还在下载时 `tex` 必然是 null，见 BindDeckArt 的注释：
            // 只把 null 贴上去，这个节点就永远不会再更新（卡组板不会因为"图到了"自己重建）。
            if (tex == null) BindDeckArt(card, imgPath);
        }

        // 常驻份数角标（叠在最下方那张完整显示的卡的左下角）
        if (g.Count > 1)
        {
            var badge = new Label
            {
                Text = "×" + WebSafeText.Int(g.Count),
                MouseFilter = Control.MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Position = new Vector2(2f, groupH - 22f),
                Size = new Vector2(46f, 18f),
            };
            badge.AddThemeColorOverride("font_color", new Color(1f, 0.96f, 0.78f));
            badge.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
            badge.AddThemeConstantOverride("outline_size", 4);
            badge.AddThemeFontSizeOverride("font_size", 14);
            node.AddChild(badge);
        }

        // 【2026-12-01 用户口径】非法卡整组盖红色透明罩：组内叠放的每一张（含被上层遮住的）都算非法，
        // 所以用整组矩形一次性覆盖，而不是逐张贴图。MouseFilter=Ignore ⇒ ±/左键仍落在组节点上。
        if (_illegalCardPaths.Contains(g.TemplatePath))
        {
            var wash = new ColorRect
            {
                Name = "__IllegalWash",
                Color = new Color(1f, 0.18f, 0.18f, 0.38f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            wash.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            node.AddChild(wash);
        }

        // 悬浮时浮出的 +/- 微按钮（默认隐藏，由 UpdateDeckHover 显隐）
        var minus = new Button
        {
            Text = "－",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            Position = new Vector2(cardW - 46f, groupH - 22f),
            CustomMinimumSize = new Vector2(20f, 20f),
            Size = new Vector2(20f, 20f),
        };
        minus.SetMeta("deck_micro", true);
        UITheme.ApplyCompactButton(minus);
        minus.Pressed += () => RemoveCard(g.TemplatePath);

        var plus = new Button
        {
            Text = "＋",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop,
            Position = new Vector2(cardW - 22f, groupH - 22f),
            CustomMinimumSize = new Vector2(20f, 20f),
            Size = new Vector2(20f, 20f),
        };
        plus.SetMeta("deck_micro", true);
        UITheme.ApplyCompactButton(plus);
        plus.Pressed += () => AddCard(g.TemplatePath);

        // 按钮比卡窄（20px），这里只是把它们压在组矩形右下角，不做额外布局
        node.AddChild(minus);
        node.AddChild(plus);

        // 交互（需求 7）：左键 +1、右键 -1
        // 先 AcceptEvent 再改数据：改数据会立刻重建卡组板（本节点被移出树），
        // 之后再 AcceptEvent 就成了空操作，事件会继续冒泡给卡组框。
        node.GuiInput += (InputEvent e) =>
        {
            if (!(e is InputEventMouseButton mb) || !mb.Pressed) return;
            if (mb.ButtonIndex == MouseButton.Left)
            {
                node.AcceptEvent();
                AddCard(g.TemplatePath);
            }
            else if (mb.ButtonIndex == MouseButton.Right)
            {
                node.AcceptEvent();
                RemoveCard(g.TemplatePath);
            }
        };

        return node;
    }

    /// <summary>
    /// 卡图颜色排序键：取该卡颜色枚举值中的**最小者**（与 `CardColor` 定义顺序一致），
    /// 无合法颜色时回落棕（中立 0）。见 `DeckBoardLayout.ColorKeyOf`。
    /// </summary>
    private static int ColorKeyOf(PlayerCardData data)
    {
        if (data?.Colors == null) return 0;
        var vals = new List<int>();
        foreach (var c in data.Colors)
        {
            if (!System.Enum.IsDefined(typeof(CardColor), c)) continue;   // 过滤哨兵/脏值
            vals.Add((int)c);
        }
        return DeckBoardLayout.ColorKeyOf(vals);
    }

    // ============================================================
    // 【2026-10-17】框外横滑条 ↔ 内建横滑条 同步
    // ============================================================

    /// <summary>框外横滑条被拖动 → 驱动卡组框横向滚动。</summary>
    private void OnDeckHBarValueChanged(double value)
    {
        if (_syncingHBar || _deckScroll == null) return;
        _deckScroll.ScrollHorizontal = Mathf.RoundToInt((float)value);
    }

    /// <summary>
    /// 每帧把内建横滑条的范围/位置同步到框外条，并按"是否横向溢出"决定显隐。
    /// 每帧做（而不是只在重建后做一次）的原因：`MaxValue/Page` 要等 ScrollContainer 完成一次布局
    /// 才更新，`CallDeferred` 仍可能赶在布局之前；而这几行每帧成本可以忽略（需求 8：性能暂不优化）。
    /// </summary>
    private void SyncDeckHBarFromScroll()
    {
        if (_deckScroll == null || _deckHBar == null) return;
        var inner = _deckScroll.GetHScrollBar();
        if (inner == null) return;

        if (!Mathf.IsEqualApprox((float)_deckHBar.MaxValue, (float)inner.MaxValue)) _deckHBar.MaxValue = inner.MaxValue;
        if (!Mathf.IsEqualApprox((float)_deckHBar.Page, (float)inner.Page)) _deckHBar.Page = inner.Page;

        // 仅当内容横向溢出时显示（且不遮挡卡片：它在卡组框下沿之外）
        bool overflow = inner.MaxValue > inner.Page + 0.5f;
        if (_deckHBar.Visible != overflow) _deckHBar.Visible = overflow;

        // 滚轮在卡组框里滚动时，框外条跟随
        if (!_syncingHBar && Mathf.Abs((float)_deckHBar.Value - (float)inner.Value) > 0.6f)
        {
            _syncingHBar = true;
            _deckHBar.Value = inner.Value;
            _syncingHBar = false;
        }
    }

    // ============================================================
    // 【2026-10-17】卡组板悬浮解析
    // ============================================================

    /// <summary>
    /// 每帧解析"鼠标落在哪个同名组上"，然后显隐该组的 +/- 微按钮并弹整卡浮层。
    ///
    /// 为什么不用 `MouseEntered/Exited`：
    ///   · 悬浮时浮出的 +/- 微按钮是 `MouseFilter=Stop` 的子控件，指针移入子控件会让父节点收到
    ///     `mouse_exited` ⇒ 按钮会在鼠标按下去的瞬间消失；
    ///   · 同名组里卡片互相遮挡，逐卡绑定 entered/exited 还要处理"被遮挡的卡"的命中。
    /// 用组矩形的几何命中一次解决两件事（组矩形 = `(col*列宽, StartY, 卡宽, 组高)`，
    /// 与卡片实际占据区域完全一致）。
    /// </summary>
    private void UpdateDeckHover()
    {
        if (_hoverPreview == null || _deckBoard == null) return;

        // 【2026-11-13 报障】**卡组库面板开着时，鼠标在面板上不许触发卡组卡片的悬浮预览**。
        // 原因：悬浮命中是拿鼠标点与"卡组框里各组节点的 GlobalRect"求交，面板浮在它们上面
        // （面板 `MoveToFront`），两者在屏幕坐标上重叠 ⇒ 鼠标明明在面板里的卡组名上，
        // 下面的卡片照样弹整卡预览，看起来像"预览穿透了面板"。
        // 判据与"点面板外自动收起"同源（都用面板的 GlobalRect），保证两个行为的边界完全一致。
        if (_deckLoadPanel != null && _deckLoadOpen
            && _deckLoadPanel.GetGlobalRect().HasPoint(GetGlobalMousePosition()))
        {
            if (_hoverGroupNode != null)
            {
                SetGroupHoverChrome(_hoverGroupNode, false);
                _hoverGroupNode = null;
            }
            _hoverPreview.HidePreview();
            return;
        }

        // 【2026-11-20 报障】**卡组内容过多时，鼠标在右侧卡池/搜索窗里悬浮会"穿透"弹出卡组卡的整卡预览**。
        // 原因：卡组内容超出可视区后，各组节点的 GlobalRect 会溢出 DeckScroll（ScrollContainer 只裁绘制与输入，
        // 但本命中是**纯几何求交**，不吃裁剪）⇒ 溢出到右侧卡池区域的那部分矩形照样命中。
        // 判据用整个卡池面板的 GlobalRect，与上面卡组库面板的写法同源（边界与"点面板外收起"完全一致）。
        if (_poolPanel != null && _poolPanel.GetGlobalRect().HasPoint(GetGlobalMousePosition()))
        {
            if (_hoverGroupNode != null)
            {
                SetGroupHoverChrome(_hoverGroupNode, false);
                _hoverGroupNode = null;
            }
            // 【2026-11-22 报障】这里**不能**一刀切 `HidePreview()`：卡池行自己的"整行悬浮预览"
            // 用的是同一个浮层，鼠标一进卡池面板就会被本行每帧关掉 ⇒ 用户看到"完全没有显示"。
            // 只有卡池行没在弹的时候才收（那时浮层里的必然是卡组板的卡，即"穿透"）。
            if (!_hoverPreview.ClickPinned && ShouldHideDeckHover(true, _rowHoverActive != null)) _hoverPreview.HidePreview();
            return;
        }

        Vector2 mouse = GetGlobalMousePosition();
        int hit = -1;
        for (int i = _groupNodes.Count - 1; i >= 0; i--)   // 后加的画在上层 ⇒ 倒序优先命中
        {
            var node = _groupNodes[i].Node;
            if (node == null || !GodotObject.IsInstanceValid(node) || !node.Visible) continue;
            if (node.GetGlobalRect().HasPoint(mouse)) { hit = i; break; }
        }

        if (hit < 0)
        {
            if (_hoverGroupNode != null)
            {
                SetGroupHoverChrome(_hoverGroupNode, false);
                _hoverGroupNode = null;
                if (!_hoverPreview.ClickPinned) _hoverPreview.HidePreview();
            }
            return;
        }

        var (group, hitNode) = _groupNodes[hit];
        if (!GodotObject.IsInstanceValid(hitNode)) { _hoverGroupNode = null; return; }
        if (ReferenceEquals(hitNode, _hoverGroupNode) &&
            (_hoverPreview.ClickPinned || ReferenceEquals(_hoverPreview.CurrentOwner, hitNode))) return;   // 没换组 ⇒ 什么都不用做

        if (_hoverGroupNode != null && GodotObject.IsInstanceValid(_hoverGroupNode))
            SetGroupHoverChrome(_hoverGroupNode, false);

        _hoverGroupNode = hitNode;
        SetGroupHoverChrome(hitNode, true);

        if (_boardData.TryGetValue(group.TemplatePath, out var data) && data != null)
            _hoverPreview.ShowFor((BaseCardData)data, hitNode.GetGlobalRect(), hitNode, PreviewSide.Right);
    }

    /// <summary>切某个组的"悬浮态外观"：抬层 + 显隐 +/- 微按钮。</summary>
    private static void SetGroupHoverChrome(Control node, bool on)
    {
        if (node == null || !GodotObject.IsInstanceValid(node)) return;
        node.ZIndex = on ? 5 : 0;      // 抬到同列其它组之上（只在组间排序，不影响框外元素）
        foreach (var child in node.GetChildren())
            if (child is Button b && b.HasMeta("deck_micro")) b.Visible = on;
    }


    /// <summary>
    /// 【2026-10-17】卡组构成统计条：按颜色、费用分别统计**张数**（按份数累计）。
    ///
    ///   · 颜色：多色卡对它的每个颜色**各计一次** —— 与构筑限制（`CouncilRestriction.GetActualCount`）
    ///     的口径一致（那条规则也是"含该颜色即计入"），所以两处数字能对上；
    ///     代价是存在多色卡时，颜色合计可能大于总张数。
    ///   · 费用：按 `Cost` 分组、升序排列；`Cost &lt; 0`（不可直接打出）单独归为"不可打出"。
    ///   · 【2026-11-20 追加】魔法领域：卡组内所有卡的领域忠诚需求 **按份数求和**，
    ///     只显示出现的领域（图标 + 合计点数），与游戏内忠诚条的领域段同形。
    ///
    /// 显示形如：<c>卡组构成： [费用图标12] [费用图标24] [颜色图标25] [领域图标6]</c>
    /// 费用段复用筛选图元，无费用用圈叉，0 费用用数字 0。
    /// </summary>
    private void RefreshDeckStats()
    {
        if (_statsLabel == null) return;

        var colorCounts = new int[9];
        var domainCounts = new int[DomainCount];
        var costCounts = new Dictionary<int, int>();
        bool any = false;

        foreach (var kv in _workingCards)
        {
            if (!_boardData.TryGetValue(kv.Key, out var data) || data == null || CoreDeckRule.IsCoreCharacter(data)) continue;
            any = true;
            int copies = kv.Value;

            bool anyColor = false;
            if (data.Colors != null)
            {
                foreach (var c in data.Colors)
                {
                    if (!System.Enum.IsDefined(typeof(CardColor), c)) continue;   // 过滤哨兵/脏值
                    int ci = (int)c;
                    if (ci < 0 || ci >= colorCounts.Length) continue;
                    colorCounts[ci] += copies;
                    anyColor = true;
                }
            }
            if (!anyColor) colorCounts[(int)CardColor.Brown] += copies;           // 无颜色按默认棕/中立

            AccumulateCardDomains(data, copies, domainCounts);

            int cost = data.Cost < 0 ? -1 : data.Cost;
            costCounts[cost] = (costCounts.TryGetValue(cost, out int n) ? n : 0) + copies;
        }

        if (!any)
        {
            _statsLabel.Text = "卡组构成：—";
            FitStatsLabelWidth();
            ClearFlow(_statsColorFlow);
            ClearFlow(_statsDomainFlow);
            ClearFlow(_statsCostFlow);
            return;
        }

        // 颜色段改图标行（2026-11-20；2026-12-01 棕图元补齐）：每个出现的颜色 = 图元 + 张数；仅图元缺失回落文字。
        if (_statsColorFlow != null)
        {
            ClearFlow(_statsColorFlow);
            for (int i = 0; i < colorCounts.Length; i++)
            {
                if (colorCounts[i] <= 0) continue;
                var c = (CardColor)i;
                var tex = DeckFilterIcons.ColorIcon(c);
                var cell = new HBoxContainer();
                cell.AddThemeConstantOverride("separation", 2);
                if (tex != null) cell.AddChild(DeckFilterIcons.MakeRect(tex, DeckFilterIcons.DisplayPixels));
                else cell.AddChild(new Label { Text = ColorCn[c] });   // 仅图元缺失（9 色均有图元，含中立棕）
                cell.AddChild(StatNumberLabel(colorCounts[i]));
                _statsColorFlow.AddChild(cell);
            }
        }

        // 领域段：图标 + 卡组里该领域的张数；卡本身没有这个领域就不占位
        if (_statsDomainFlow != null)
        {
            ClearFlow(_statsDomainFlow);
            for (int i = 0; i < domainCounts.Length; i++)
            {
                if (domainCounts[i] <= 0) continue;
                var tex = DeckFilterIcons.DomainIcon((MagicDomain)i);
                if (tex == null) continue;
                var cell = new HBoxContainer { TooltipText = DomainCn[(MagicDomain)i] };
                cell.AddThemeConstantOverride("separation", 2);
                cell.AddChild(DeckFilterIcons.MakeRect(tex, DeckFilterIcons.DisplayPixels));
                cell.AddChild(StatNumberLabel(domainCounts[i]));
                _statsDomainFlow.AddChild(cell);
            }
        }

        // 费用档按与筛选一致的顺序显示。图元缺失时保留可辨认的文字和张数。
        if (_statsCostFlow != null)
        {
            ClearFlow(_statsCostFlow);
            var costs = new List<int>(costCounts.Keys);
            costs.Sort();   // int 升序：Int32 默认比较器，不碰 ICU
            foreach (int c in costs)
            {
                var tex = DeckFilterIcons.CostIcon(c);
                string caption = c < 0 ? "无法打出（无费用）" : WebSafeText.Int(c) + "费";
                var cell = new HBoxContainer { TooltipText = caption };
                cell.AddThemeConstantOverride("separation", 2);
                if (tex != null) cell.AddChild(DeckFilterIcons.MakeRect(tex, DeckFilterIcons.DisplayPixels));
                else
                {
                    var fb = new Label { Text = caption };
                    fb.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
                    cell.AddChild(fb);
                }
                cell.AddChild(StatNumberLabel(costCounts[c]));
                _statsCostFlow.AddChild(cell);
            }
        }

        _statsLabel.Text = "卡组构成：";
        FitStatsLabelWidth();
    }

    /// <summary>`MagicDomain` 的取值个数（Mind/Divine/Star/Death/Blood）。</summary>
    private const int DomainCount = 5;

    /// <summary>
    /// 【2026-11-21 修正】把一张卡**自身所属**的魔法领域按份数累加进 `counts`（下标＝`MagicDomain` 枚举值）。
    /// 口径＝`MagicDomains`（卡面领域归属，与卡详栏 DomainsText 同源）：卡组里有一份该领域的卡就 +1 份；
    /// **不是** `DomainLoyaltyRequirements`（那是打出该卡需要的忠诚点数，不参与构成条统计）。
    /// 同一张卡重复写同一个领域只计一次；脏值（越界枚举 / 哨兵 -1）跳过。
    /// 抽成独立方法是为了让守门能直接喂假数据断言，不必拉起整个构筑界面。
    /// </summary>
    public static void AccumulateCardDomains(PlayerCardData data, int copies, int[] counts)
    {
        if (data == null || counts == null || copies <= 0) return;
        var domains = data.MagicDomains;
        if (domains == null) return;
        var seen = new bool[counts.Length];
        foreach (var d in domains)
        {
            int di = (int)d;
            if (di < 0 || di >= counts.Length) continue;   // 过滤哨兵 -1 / 脏值
            if (seen[di]) continue;                        // 同卡同领域只算一次
            seen[di] = true;
            counts[di] += copies;
        }
    }

    private static void ClearFlow(Container flow)
    {
        if (flow == null) return;
        var olds = new List<Node>(flow.GetChildren());
        for (int i = 0; i < olds.Count; i++)
        {
            flow.RemoveChild(olds[i]);   // 红线：先 RemoveChild 再 QueueFree
            olds[i].QueueFree();
        }
    }

    private static Label StatNumberLabel(int n)
    {
        var lab = new Label { Text = WebSafeText.Int(n), VerticalAlignment = VerticalAlignment.Center };
        lab.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        return lab;
    }

    /// <summary>
    /// 【2026-11-20 报障】卡组构成的**费用整段不显示**。
    /// 根因：StatsLabel 上一轮改成 `ShrinkBegin`（为了"贴费用右侧"），而场景里它是 `clip_text = true`——
    /// 开了裁剪的 Label 在 `ShrinkBegin` 下拿不到"文字实际宽度"作最小宽度（裁剪模式把它算成 0/1），
    /// 于是被 BoxContainer 分到 0 宽 ⇒ 文字整段消失（不是被删了，是宽度塌了）。
    /// 这里按主题字体实测文字宽度并写成 `CustomMinimumSize`，宽度不再依赖 Label 内部的裁剪/最小宽算法；
    /// 配合 `ClipText = false`（见 `_Ready`），既不裁字也不会塌成 0。
    /// 【Web 安全】只用 `Font.GetStringSize`（引擎侧度量），不碰 ICU/NumberFormat。
    /// </summary>
    private void FitStatsLabelWidth()
    {
        if (_statsLabel == null) return;
        string text = _statsLabel.Text ?? "";
        float w = 0f;
        try
        {
            var font = _statsLabel.GetThemeFont("font");
            if (font != null)
                w = font.GetStringSize(text, HorizontalAlignment.Left, -1f, DeckFilterIcons.TextPixels).X;
        }
        catch (System.Exception)
        {
            // 主题字体还没就绪：退回按字宽估算（宁可略宽，也不许塌成 0）
            w = text.Length * DeckFilterIcons.TextPixels;
        }
        if (w <= 0f) w = text.Length * DeckFilterIcons.TextPixels;
        _statsLabel.CustomMinimumSize = new Vector2(Mathf.CeilToInt(w) + 6, 0);
    }

    private void RefreshDeckView()
    {
        ulong __t0 = Time.GetTicksMsec();
        foreach (var (path, count) in _poolCounts)
            count.Text = $"已入组 {_workingCards.GetValueOrDefault(path)}";
        // 【2026-10-20 缺陷修复】这里原有一句 `_fillToken++`，注释说是"作废可能在途的卡池渐进填充"。
        // 但 `_fillToken` 只被 `FillTexturesProgressive` 用作守卫，而该填充**只往卡池行的缩略图上贴图**
        // （`pending` 全部来自 `BuildCardPanel` 的 `thumb`），与卡组板一个节点都不共享 ⇒ 根本不需要作废。
        // 加了反而把**刚排上的那一批**直接掐死：
        //   `_Ready` 顺序是 `RefreshPoolView()`（排上填充、token=N）→ `LoadDeckFromFile()` →
        //   `RefreshDeckView()`（token=N+1）⇒ 填充在贴完第 1 张后就发现 token 变了而退出，
        //   于是**首次进入卡组编辑界面的卡池整页只剩牌背**（用户实测；翻页重刷后 token 才对上、恢复正常）。
        // 移除后：进屏即正常贴图；加卡/删卡引发的卡组板重建也不会再打断卡池填充。

        // 【2026-12-01】先算非法卡，再重建卡组板：BuildDeckGroupNode 用这份结果给整组盖红罩。
        _illegalCardPaths.Clear();
        foreach (var p in CollectIllegalCardPaths()) _illegalCardPaths.Add(p);

        // 【2026-10-17】卡组框改为"固定尺寸列式卡组板"：一次重建全部同名组节点（取代原来的逐行 HBox）
        RebuildDeckBoard();
        // 秘社信息条（卡组框之外；内容量保持原样：卡图 + 名称 + 移除）
        BuildCouncilInfoStrip();

        int total = GetDeckCardCount();
        _countLabel.Text = $"{total} 张";
        _deckClearButton.Disabled = total == 0 && string.IsNullOrEmpty(_workingCouncil);
        // 卡组构成统计条（颜色数量 + 费用数量），必须在 RebuildDeckBoard 之后调用：
        // 它复用那一趟已加载好的模板缓存 _boardData，不额外 Load 模板。
        RefreshDeckStats();

        GD.Print($"【DeckBuilder】刷新卡组视图：共 {total} 张 / 卡种 {_workingCards.Count} / 组 {_groupNodes.Count}");
        WebPerfParams.Summary(
            $"deck.view cards={total} kinds={_workingCards.Count} groups={_groupNodes.Count} "
            + $"total={Time.GetTicksMsec() - __t0}ms");

        // 【2026-10-12 Web 修复】原来是 `$"卡组{System.DateTime.Now:HHmmss}"`。
        // 自定义日期时间格式串会走 DateTimeFormatInfo → 全球化/ICU 路径，
        // 实测在魔改版 Web 运行时上让 wasm 直接 abort（本行正是 RefreshDeckView 的最后崩点）。
        // 改用 NowHHmmss()（引擎 Time 单例 + 纯手工取数字，见方法注释）。
        if (string.IsNullOrEmpty(_nameEdit.Text))
            _nameEdit.PlaceholderText = "卡组" + NowHHmmss();

        // 【秘社批次】每次卡组变动都重算构筑限制进度（展示 + 为保存拦截准备）
        RefreshRestrictionView();
        // 【同名张数批次 · 2026-10-31】与秘社限制同步刷新（只提示；保存时汇总进确认框）
        RefreshCopyLimitView();
    }

    /// <summary>
    /// 【2026-10-12 Web 修复】安全地取「当前时间 HHmmss」。
    ///
    /// 不能写 `System.DateTime.Now.ToString("HHmmss")`：带格式串的日期时间格式化会经过
    /// DateTimeFormatInfo（全球化/ICU），在魔改版 Web 运行时上会让 wasm 直接 abort。
    /// 这里改用 Godot 的 Time 单例取 "HH:MM:SS"（引擎返回 String，属已验证安全的那条封送路径），
    /// 再用纯 ASCII 数字筛选凑出 6 位数字——全程不碰任何全球化代码。
    /// 桌面端结果与原先一致（同为本地时间的 HHmmss）。
    /// </summary>
    private static string NowHHmmss()
    {
        try
        {
            string t = Godot.Time.GetTimeStringFromSystem();
            if (!string.IsNullOrEmpty(t))
            {
                string digits = "";
                for (int i = 0; i < t.Length && digits.Length < 6; i++)
                {
                    char c = t[i];
                    if (c >= '0' && c <= '9') digits += c;
                }
                if (digits.Length == 6) return digits;
            }
        }
        catch (System.Exception)
        {
            // 引擎接口不可用时退化为固定后缀（仅影响默认卡组名，不影响功能）
        }
        return "000000";
    }

    // ============================================================
    // 加载 / 保存 / 返回
    // ============================================================
    /// <summary>
    /// 载入卡组文件（唯一入口：下拉列表点选、以及从主菜单/房间带入的编辑目标）。
    /// 除了打开卡组，**同时把卡组名回填到输入框**（需求 1）；保存时按这个名字覆盖同名文件。
    /// </summary>
    private void LoadDeckFromFile(string path)
    {
        var deck = DeckListLoader.Load(path);
        if (deck == null) return;
        _workingCards.Clear();
        foreach (var e in deck.Cards)
            _workingCards[e.TemplatePath] = _workingCards.GetValueOrDefault(e.TemplatePath) + e.Copies;
        if (!string.IsNullOrEmpty(deck.CoreCharacterPath)
            && CoreDeckRule.IsCoreCharacter(CardTemplateLookup.LoadPlayerByPath(deck.CoreCharacterPath)))
            _workingCards[deck.CoreCharacterPath] = _workingCards.GetValueOrDefault(deck.CoreCharacterPath) + 1;
        // 文件名兜底：老卡组 JSON 可能没有 deckName，此时用文件名当卡组名（否则输入框一片空白）
        _nameEdit.Text = WebSafeText.IsNullOrWhiteSpaceAscii(deck.DeckName)
            ? System.IO.Path.GetFileNameWithoutExtension(path)
            : deck.DeckName;
        if (deck.Councils.Count > 0) _workingCouncil = deck.Councils[0].TemplatePath;
        _loadedDeckPath = path;   // 【2026-11-29】「删除」按钮默认删这一份
        RefreshDeckView();
        GD.Print($"【DeckBuilder】已载入卡组：{path}");
    }

    // ============================================================
    // 【秘社批次】构筑限制：展示 + 保存拦截
    // ============================================================
    /// <summary>
    /// 【秘社批次】运行期创建"秘社限制"面板。
    /// 【2026-10-17 卡组框重做】改挂在 **卡组框之外** 的信息带里（`DeckPanel/InfoPanel/RestrictionScroll`）：
    /// 卡组板现在要独占整个卡组框（列高 = 框可视高度），不能再用 `DeckScroll.OffsetTop = 56` 给它让位。
    /// 明细过长时由外层 ScrollContainer 滚动，不挤压卡组框。
    /// </summary>
    private void BuildRestrictionPanel()
    {
        var host = GetNodeOrNull<ScrollContainer>("DeckPanel/InfoPanel/RestrictionScroll");
        if (host == null) return;
        UITheme.ApplyInset(host, outlined: false);

        _restrictionBox = new VBoxContainer { Name = "RestrictionBox", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _restrictionBox.AddThemeConstantOverride("separation", 2);
        host.AddChild(_restrictionBox);

        _restrictionSummary = new Label { Name = "RestrictionSummary", Text = "" };
        _restrictionSummary.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _restrictionBox.AddChild(_restrictionSummary);

        // 动态行独立成容器：RefreshRestrictionView 只清这里，不再"除了摘要全删"（否则会误删同级面板）
        _restrictionLines = new VBoxContainer
        {
            Name = "RestrictionLines",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _restrictionLines.AddThemeConstantOverride("separation", 2);
        _restrictionBox.AddChild(_restrictionLines);

        // 【同名张数批次 · 2026-10-31】与秘社限制同区展示（规则主实现＝DeckCopyLimit，
        // 与服务端 GameDeckValidator 共用；此处只提示，不拦截保存）。
        _copyLimitBox = new VBoxContainer
        {
            Name = "CopyLimitBox",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _copyLimitBox.AddThemeConstantOverride("separation", 2);
        _restrictionBox.AddChild(_copyLimitBox);

        _copyLimitSummary = new Label { Name = "CopyLimitSummary", Text = "" };
        _copyLimitSummary.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        _copyLimitBox.AddChild(_copyLimitSummary);

        _copyLimitLines = new VBoxContainer
        {
            Name = "CopyLimitLines",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _copyLimitLines.AddThemeConstantOverride("separation", 2);
        _copyLimitBox.AddChild(_copyLimitLines);
    }

    /// <summary>
    /// 重算并渲染当前秘社的构筑限制进度。逐条显示 `Describe(actual)`；满足=绿色、不满足=红色。
    /// 返回未满足的明细列表（空＝全部满足）——`CollectDeckViolations` 用它汇总违规原因。
    /// </summary>
    private List<(string text, bool ok, int actual, int required)> RefreshRestrictionView()
    {
        var result = new List<(string, bool, int, int)>();
        // 面板/行容器已随界面销毁（切场景、重建 UI）时只跳过展示，不让保存流程炸掉。
        if (_restrictionBox == null || !GodotObject.IsInstanceValid(_restrictionBox)) return result;
        if (_restrictionLines == null || !GodotObject.IsInstanceValid(_restrictionLines)) return result;

        foreach (var child in _restrictionLines.GetChildren())
        {
            // 先摘下再 QueueFree：QueueFree 只排队到帧末，同一帧内旧行仍算子节点
            // （连续刷新时会导致行数虚增、布局抖动；测试里也会把"已清空"读成还有行）。
            _restrictionLines.RemoveChild(child);
            child.QueueFree();
        }

        var council = string.IsNullOrEmpty(_workingCouncil)
            ? null
            : Script.IO.CardTemplateLookup.LoadCouncilByPath(_workingCouncil);
        var expanded = BuildExpandedWorkingDeck(out int coreCount);
        var selectedCouncil = council == null ? System.Array.Empty<CouncilCardData>() : new[] { council };
        var cardRestrictions = CardCouncilRestriction.Describe(expanded, selectedCouncil);
        string coreError = CoreDeckRule.Validate(council, coreCount);
        if (coreError != null) cardRestrictions.Insert(0, coreError);
        if (council?.HasRestrictions != true && cardRestrictions.Count == 0 && !CoreDeckRule.UsesCoreArea(council))
        {
            _restrictionSummary.Text = "秘社限制：无（该秘社未声明构筑限制）";
            _restrictionSummary.Modulate = Colors.White;
            return result;
        }

        bool allOk = cardRestrictions.Count == 0;
        foreach (string message in cardRestrictions)
        {
            result.Add((message, false, 0, 1));
            _restrictionLines.AddChild(new Label
            {
                Text = "✘ " + message,
                Modulate = UITheme.Danger,
                AutowrapMode = TextServer.AutowrapMode.Arbitrary,
            });
        }
        if (CoreDeckRule.UsesCoreArea(council) && coreError == null)
            _restrictionLines.AddChild(new Label { Text = "✔ 修格斯核心角色（1 张）", Modulate = UITheme.Success });
        foreach (var r in council?.Restrictions ?? new Godot.Collections.Array<CouncilRestriction>())
        {
            if (r == null) continue;
            int actual = r.GetActualCount(expanded);
            bool ok = r.IsSatisfiedBy(expanded);
            if (!ok) allOk = false;
            result.Add((r.Describe(actual), ok, actual, r.RequiredCount));

            var line = new Label { Text = (ok ? "✔ " : "✘ ") + r.Describe(actual) };
            line.Modulate = ok ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.5f, 0.5f);
            // 【2026-10-12】--wp-nowrap 时退回按字符换行（理由见 MakeTextLine 注释）
            line.AutowrapMode = WebPerfParams.NoWordWrap
                ? TextServer.AutowrapMode.Arbitrary
                : TextServer.AutowrapMode.WordSmart;
            _restrictionLines.AddChild(line);
        }

        string title = council == null ? "构筑限制" : $"秘社「{council.CardName}」限制";
        _restrictionSummary.Text = $"{title}：{(allOk ? "已达成" : "未达成 · 卡组不合法")}";
        _restrictionSummary.Modulate = allOk ? new Color(0.55f, 0.95f, 0.55f) : new Color(1f, 0.6f, 0.4f);
        return result;
    }

    /// <summary>
    /// 按份数把当前编辑态展开成"实际张数"的玩家卡列表（构筑规则一律按张数统计，不能按卡种计）。
    /// 秘社限制与同名张数限制**共用**本方法，保证两处看到的是同一份卡组。
    /// </summary>
    private List<PlayerCardData> BuildExpandedWorkingDeck(out int coreCount)
    {
        var expanded = new List<PlayerCardData>();
        coreCount = 0;
        foreach (var kv in _workingCards)
        {
            var data = Script.IO.CardTemplateLookup.LoadPlayerByPath(kv.Key);
            if (data == null) continue;
            if (CoreDeckRule.IsCoreCharacter(data))
            {
                coreCount += kv.Value;
                continue;
            }
            for (int c = 0; c < kv.Value; c++) expanded.Add(data);
        }
        return expanded;
    }

    /// <summary>
    /// 【同名张数批次 · 2026-10-31】重算并渲染同名限制（同名牌 ≤3 / 牌面带「唯一」⇒ ≤1 /
    /// 卡文"构筑时数量没有限制"的卡名豁免，如 JC125）。
    ///
    /// 判定本身**不在本类实现**：一律调 `DeckCopyLimit`（与服务端 `GameDeckValidator` 同一份代码），
    /// 否则会出现"界面认为合法、进房间被拒"的口径漂移。
    /// 返回违规明细文案（空＝全部满足）——`CollectDeckViolations` 用它汇总成保存前提示。
    /// </summary>
    private List<string> RefreshCopyLimitView()
    {
        var violations = new List<string>();
        // 同上：面板已销毁时静默返回（空集＝不阻塞保存；展示已经没意义了）。
        if (_copyLimitBox == null || !GodotObject.IsInstanceValid(_copyLimitBox)) return violations;
        if (_copyLimitLines == null || !GodotObject.IsInstanceValid(_copyLimitLines)) return violations;

        foreach (var child in _copyLimitLines.GetChildren())
        {
            _copyLimitLines.RemoveChild(child);
            child.QueueFree();
        }

        var council = string.IsNullOrEmpty(_workingCouncil) ? null : Script.IO.CardTemplateLookup.LoadCouncilByPath(_workingCouncil);
        var councilList = council == null ? new List<CouncilCardData>() : new List<CouncilCardData> { council };
        foreach (var g in DeckCopyLimit.Inspect(BuildExpandedWorkingDeck(out _), councilList))
        {
            if (!g.IsViolation) continue;
            string text = g.Describe();
            violations.Add(text);

            var line = new Label { Text = "✘ " + text };
            line.Modulate = new Color(1f, 0.5f, 0.5f);
            line.AutowrapMode = WebPerfParams.NoWordWrap
                ? TextServer.AutowrapMode.Arbitrary
                : TextServer.AutowrapMode.WordSmart;
            _copyLimitLines.AddChild(line);
        }

        string head = $"同名张数限制（每名 ≤{DeckCopyLimit.MaxCopiesPerName} 张，"
                    + $"唯一牌 ≤{DeckCopyLimit.MaxCopiesPerNameUnique} 张）：";
        _copyLimitSummary.Text = violations.Count == 0 ? head + "已达成" : head + $"{violations.Count} 项超出";
        _copyLimitSummary.Modulate = violations.Count == 0
            ? new Color(0.55f, 0.95f, 0.55f)
            : new Color(1f, 0.6f, 0.4f);
        return violations;
    }

    /// <summary>卡组内卡牌的总张数（按份数累计，不含秘社卡）。</summary>
    private int GetDeckCardCount()
    {
        int total = 0;
        foreach (var kv in _workingCards)
            if (!CoreDeckRule.IsCoreCharacter(CardTemplateLookup.LoadPlayerByPath(kv.Key))) total += kv.Value;
        return total;
    }

    /// <summary>
    /// 汇总当前卡组的违规原因（空列表＝完全合法）。
    /// 违规仅用于提示，**不再直接拦截保存**：用户在确认框里点"确认"后仍可落盘。
    /// </summary>
    private List<string> CollectDeckViolations()
    {
        var reasons = new List<string>();

        // ① 不符合秘社构筑规则：逐条列出未达成的限制明细
        var failures = RefreshRestrictionView();
        var bad = failures.FindAll(f => !f.ok);
        if (bad.Count > 0)
            reasons.Add("不符合秘社构筑规则：" + string.Join("；", bad.ConvertAll(f => f.text)));

        // ② 卡组数量不足
        int total = GetDeckCardCount();
        if (total < MinDeckSize)
            reasons.Add($"卡组数量不足：当前 {total} 张，至少需要 {MinDeckSize} 张");

        // ③ 同名张数（同名牌 ≤3 / 唯一牌 ≤1 / 卡文"数量不限"的卡名豁免）
        var copyBad = RefreshCopyLimitView();
        if (copyBad.Count > 0)
            reasons.Add("同名卡超出构筑限制：" + string.Join("；", copyBad));

        return reasons;
    }

    /// <summary>
    /// 【2026-12-01 用户口径】逐**模板路径**算出"非法卡"，供卡组板整组盖红色透明罩。
    ///
    /// 与 `CollectDeckViolations` 共用同一批判据源（`DeckCopyLimit` / `CardCouncilRestriction` /
    /// `CouncilRestriction`），但只标**能归因到具体卡**的违规：
    ///  · 同名超限 ⇒ 该卡名的**全部模板**（含跨编号同名卡，与 `DeckCopyLimit` 的聚合口径一致）；
    ///  · 卡级秘社组织限定不满足 ⇒ 该卡；
    ///  · 白名单模式下不被允许的牌 ⇒ 该卡（"只能包含…"的违规张数由它逐张构成）；
    ///  · 指示物卡（TK*）与模板加载失败的条目 ⇒ 该卡。
    /// 卡组总张数不足、数量要求模式未达成无法归因到单张牌，不在这里标。
    /// </summary>
    private HashSet<string> CollectIllegalCardPaths()
    {
        var illegal = new HashSet<string>();
        var pathData = new List<KeyValuePair<string, PlayerCardData>>();
        var corePaths = new List<string>();
        int coreCount = 0;
        var expanded = new List<PlayerCardData>();
        foreach (var kv in _workingCards)
        {
            var data = Script.IO.CardTemplateLookup.LoadPlayerByPath(kv.Key);
            if (data == null) { illegal.Add(kv.Key); continue; }
            if (CoreDeckRule.IsCoreCharacter(data))
            {
                corePaths.Add(kv.Key);
                coreCount += kv.Value;
                continue;
            }
            pathData.Add(new KeyValuePair<string, PlayerCardData>(kv.Key, data));
            for (int c = 0; c < kv.Value; c++) expanded.Add(data);
            if (Script.Manager.TokenLifecycleRule.IsTokenTemplate(data)) illegal.Add(kv.Key);
        }

        var council = string.IsNullOrEmpty(_workingCouncil)
            ? null : Script.IO.CardTemplateLookup.LoadCouncilByPath(_workingCouncil);
        if (CoreDeckRule.Validate(council, coreCount) != null) illegal.UnionWith(corePaths);
        // 同名张数：按卡名聚合，违规名下的所有模板全标（组内每张都盖住）
        var badNames = new HashSet<string>();
        foreach (var g in DeckCopyLimit.Inspect(expanded, council == null ? null : new[] { council }))
            if (g.IsViolation) badNames.Add(g.Name);
        foreach (var kv in pathData)
        {
            string key = string.IsNullOrWhiteSpace(kv.Value.CardName) ? (kv.Value.UID ?? "") : kv.Value.CardName;
            if (badNames.Contains(key)) illegal.Add(kv.Key);
        }

        var selectedCouncil = council == null ? System.Array.Empty<CouncilCardData>() : new[] { council };
        foreach (var kv in pathData)
            if (CardCouncilRestriction.Violations(kv.Value, selectedCouncil).Any()) illegal.Add(kv.Key);
        // 白名单模式：既不在 AllowedColors、又没命中例外的牌逐张违规
        if (council != null && council.Restrictions != null)
            foreach (var r in council.Restrictions)
            {
                if (r == null) continue;
                if (r.LimitToOneNonNeutralColor)
                {
                    var minority = CouncilRestriction.LeastRepresentedNonNeutralColors(expanded);
                    foreach (var kv in pathData)
                        if (kv.Value.Colors?.Any(minority.Contains) == true) illegal.Add(kv.Key);
                }
                else if (r.UseWhitelist && r.CountViolations(expanded) > r.ExceptionMaxCount)
                {
                    foreach (var kv in pathData)
                        if (!r.IsAllowedInWhitelist(kv.Value)) illegal.Add(kv.Key);
                }
            }
        return illegal;
    }

    private void OnSave()
    {
        // 【2026-10-12 Web 修复】原来用 $"{DateTime.Now:HHmmss}"，格式化会走全球化路径 → Web 上 abort；
        // 统一改用 NowHHmmss()。（.Trim() 只裁 ASCII 空白，走共享的 Web 安全实现）
        string name = string.IsNullOrWhiteSpace(_nameEdit.Text) ? "卡组" + NowHHmmss() : WebSafeText.TrimAscii(_nameEdit.Text);

        // 【违规校验】非法卡组不再被直接拦截，而是先弹窗说明原因，由用户决定是否继续保存。
        var violations = CollectDeckViolations();
        if (violations.Count > 0)
        {
            GD.Print($"【DeckBuilder】⚠ 违规卡组待用户确认：{string.Join(" | ", violations)}");
            ConfirmSaveViolation(name, violations);
            return;
        }

        SaveDeck(name);
    }

    /// <summary>弹出"确认 / 取消"双按钮提示框，说明违规原因；确认才真正落盘。</summary>
    private void ConfirmSaveViolation(string name, List<string> violations)
    {
        var detail = string.Join("\n", violations.ConvertAll(v => "· " + v));
        // 【2026-11-29】与删除确认同一套自绘弹窗：点外面＝取消（不保存）
        ShowDeckConfirm("卡组违规确认",
            $"该卡组存在以下问题：\n{detail}\n\n是否仍然保存？", "确认", () => SaveDeck(name));
    }

    /// <summary>真正把编辑中的卡组写入 ../Decks。</summary>
    private DeckList BuildWorkingDeck(string display)
    {
        var deck = new DeckList { DeckName = display };
        foreach (var kv in _workingCards)
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = kv.Key, Copies = kv.Value });
        // 秘社单独成列（不在 Cards 里，避免被当作可抽取的卡牌）；未选择秘社则不写
        if (!string.IsNullOrEmpty(_workingCouncil))
            deck.Councils.Add(new DeckList.DeckEntry { TemplatePath = _workingCouncil, Copies = 1 });
        CoreDeckRule.MoveListedCoreToSlot(deck, CardTemplateLookup.LoadCouncilByPath(_workingCouncil));

        return deck;
    }

    private void SaveDeck(string name)
    {
        string display = string.IsNullOrWhiteSpace(name) ? "卡组" + NowHHmmss() : WebSafeText.TrimAscii(name);

        var deck = BuildWorkingDeck(display);

        // 【2026-11-13 报障修复】原来写 `res://Decks/…`：导出包里 res:// 是 pck 内部、只读，
        // FileAccess.Open(Write) 拿不到句柄 ⇒ Web 版"点保存没反应、卡组消失"。
        // 现在统一写 user://Decks（桌面＝用户数据目录，Web＝IndexedDB）。
        string path = DeckCatalog.SavePath(display);
        if (!DeckListLoader.Save(deck, path))
        {
            ShowMessage("保存失败：无法写入本地存储。\n\n"
                + "如果用的是浏览器，请确认没有开无痕模式、且没有禁用本站的站点数据；"
                + "允许后重新保存即可。");
            return;
        }
        // 输入框回填"实际用于文件名的名字"：名字里若有非法文件名字符会被替换成下划线，
        // 回填后下次保存仍命中同一个文件（真正实现"按卡组名覆盖"）。
        _nameEdit.Text = DeckCatalog.DisplayName(path);
        _loadedDeckPath = path;   // 【2026-11-29】刚保存的这份即「删除」的默认目标
        DeckCatalog.InvalidateFacets();   // 新/改过的卡组，颜色缓存要重算
        // 【2026-10-20】刚保存的卡组即成为新的"默认卡组"（写盘 + 同步 GameManager）。
        // 原先是直接写 GameManager 两个字段，现在统一走 DeckSelection，保证与房间页口径一致。
        DeckSelection.Remember(path);
        GD.Print($"【DeckBuilder】卡组已保存：{path}");

        LogDeckConnection("SaveDeck", OnlineClientContext.Session);
        if (!HomeLoginPanel.IsLoggedIn)
        {
            ShowMessage("已保存到本地。登录账号后会自动把本地卡组同步到云端。");
            return;
        }

        string json = DeckListLoader.ToJsonText(deck);
        WithCloudSession(GetNode<Button>("DeckPanel/DeckBar/SaveButton"), "已保存到本地，未上传云端。",
            session => SendCloudSave(session, path, json));
    }

    private void SendCloudSave(ClientSession session, string path, string json)
    {
        string token = OnlineClientPrefs.AuthToken;
        if (string.IsNullOrEmpty(token))
        {
            ShowMessage("已保存到本地。请回首页重新登录后再上传云端。");
            return;
        }
        var button = GetNode<Button>("DeckPanel/DeckBar/SaveButton");
        string label = button.Text;
        button.Disabled = true;
        button.Text = "上传中…";
        CloudDeckSync.SendSave(session, DeckCatalog.DisplayName(path), json, GetTree().CreateTimer(12), response =>
        {
            bool visible = GodotObject.IsInstanceValid(this) && IsInsideTree();
            if (visible)
            {
                button.Disabled = false;
                button.Text = label;
            }
            if (!ReferenceEquals(session, OnlineClientContext.Session) || !OnlineClientPrefs.AccountBound
                || OnlineClientPrefs.AuthToken != token || response == null)
            {
                if (visible) ShowMessage("已保存到本地。未能确认云端保存结果，请重新同步后查看。");
                return;
            }
            if (!response.Ok)
            {
                if (visible) ShowMessage("已保存到本地。云端保存失败：" + (response.ErrorText ?? response.ErrorCode.ToString()));
                return;
            }
            string savedName = response.Deck?.Name ?? DeckCatalog.DisplayName(path);
            bool mirrored = CloudDeckCache.WriteRaw(savedName, json);
            if (mirrored) DeckListLoader.FlushWebUserFs();
            if (!visible) return;
            RefreshDeckLoadList();
            ShowMessage(mirrored ? "已保存：本地一份 + 云端一份（账号：" + OnlineClientPrefs.LoginName + "）。"
                : "本地和云端均已保存，但云端列表更新失败，请重新同步。");
        });
    }

    private static void LogDeckConnection(string action, ClientSession session)
    {
        GD.Print($"[DeckBuilder] {action} session={session?.MySessionId ?? "none"} connected={session?.IsConnected} hello={session?.IsHelloAcked} failed={session?.LinkFailed} bound={OnlineClientPrefs.AccountBound} token={!string.IsNullOrEmpty(OnlineClientPrefs.AuthToken)}");
    }

    private void OnBack()
    {
        GameManager.Instance.GoToState(GameManager.GameState.MainMenu);
    }

    /// <summary>弹一个轻量提示窗（构筑限制拦截等场景用；不依赖场景节点，运行期创建）。</summary>
    private void ShowMessage(string message)
    {
        // 【2026-11-29 用户口径】提示框改成自绘弹窗：**点弹窗外面即可关闭**
        //（`AcceptDialog` 是 Window，点外面不会关，用户明确要求可点外面关掉）。
        ShowDeckMessage("卡组提示", message);
    }

    // 【2026-11-13】原来的 SanitizeFileName 用 System.IO.Path.GetInvalidFileNameChars()，
    // 已迁到 DeckCatalog.SanitizeFileName（固定字符集，避免 wasm 与桌面实现差异）。

    // ============================================================
    // 【卡池结构化检索 · 2026-10-17】高级筛选面板
    //   运行期动态创建（沿用 BuildRestrictionPanel 的惯例，避免 .tscn 与字段漂移）。
    //   布局：FilterModeBar / SearchBox（既有，保持原位）→ FilterToggleBar → FilterBox → PoolScroll。
    //   展开时按像素把 PoolScroll 下推（而非改 .tscn 锚点），并给 PoolScroll 保底 ≥150px。
    // ============================================================
    private HBoxContainer _filterToggleBar;
    private Button _filterToggleButton;
    private ScrollContainer _filterBoxScroll;
    private VBoxContainer _filterBox;
    /// <summary>【2026-11-29】「卡名」框（原「卡号」框位置；卡号职能已并入顶部搜索框）。</summary>
    private LineEdit _fNameBox;
    private LineEdit _fSubNameBox;
    private LineEdit _fSubCatBox;
    private OptionButton _fCategoryOption;
    private OptionButton _fDomainOption;
    private OptionButton _fColorOption;
    private OptionButton _fOrgOption;
    /// <summary>【2026-11-29】卡包下拉（基础/序曲/洛城/间奏/帷幕/星光/传奇/霸权/霸回）。</summary>
    private OptionButton _fPackOption;
    /// <summary>组织下拉项与索引一一对应：下标 0 = 「不限」（空串），其余为索引里去重后的组织名。</summary>
    private readonly List<string> _orgOptions = new List<string>();
    private CheckBox _fUniqueCheck;
    private readonly LineEdit[] _fAttrEdits = new LineEdit[DeckFilterModel.AttrCount];
    private HFlowContainer _fLoyaltyDisplay;
    private Button _fAddLoyaltyButton;
    private Button _fClearLoyaltyButton;
    private ScrollContainer _poolScroll;

    /// <summary>右侧卡池面板（含搜索窗/筛选面板）。用于悬浮命中时"面板范围内一律不算卡组卡"的边界判定。</summary>
    private Control _poolPanel;
    private bool _filterExpanded;

    /// <summary>7 个属性的流式行（单行优先、窄了自动折行）。`ReflowPoolTop` 要按它的宽度算高度。</summary>
    private HFlowContainer _attrFlow;

    // ---- 【2026-11-29 用户口径】费用档位行：占用原「条件改动即时生效」提示文字的位置 ----
    /// <summary>
    /// 费用档位行（`费用：× 0 1 … 9 19 全选 反选`），只在高级筛选**展开**时显示。
    /// 【2026-12-01】档位改成每个真实费用各一档、图元替代数字；宽度不够时从最高费用端隐藏
    /// （见 <see cref="FitCostBar"/>），隐藏的档位同时退出筛选（<see cref="DeckFilterModel.ActiveCostSlots"/>）。
    /// </summary>
    private HBoxContainer _costBar;
    /// <summary>费用档位按钮（下标口径同 <see cref="DeckFilterModel.CostSlotValues"/>）。</summary>
    private readonly Button[] _costButtons = new Button[DeckFilterModel.CostSlotCount];

    /// <summary>档位按钮尺寸：图元缩到 <see cref="DeckFilterIcons.TextPixels"/>(24) + 按钮内边距；
    /// 不复用通用 30px，否则紧凑的 Toggle 行会被 12 个 30px 图标撑爆。</summary>
    private static readonly Vector2 CostSlotButtonSize = new Vector2(34f, 32f);

    // ---- 【2026-11-02】去掉「搜索」按钮，改为条件改动即时生效 ----
    /// <summary>文本类条件（卡号/副卡名/子类别/7 个属性）的防抖计时器：停止输入 250ms 后才真正搜一次。</summary>
    private Timer _filterDebounce;
    /// <summary>程序化回填控件（如索引就绪后重建组织下拉、Select 还原选中项）时置 true，避免反触发一次搜索。</summary>
    private bool _syncingFilterUi;
    /// <summary>上一次真正渲染出来的卡池路径快照：条件变了但结果集一模一样就直接跳过重绘（省一次 12 行重建）。</summary>
    private readonly List<string> _lastPoolPaths = new List<string>();
    /// <summary>上一次渲染的是第几页（0 基）；-1 = 未知/非卡牌列表。用于判断"结果集没变但页码被重置"时仍需重绘。</summary>
    private int _lastRenderedPage = -1;

    // 忠诚添加弹窗
    private PopupPanel _loyaltyPopup;
    private OptionButton _loyaltyTargetOption;
    private LineEdit _loyaltyAmountEdit;

    /// <summary>类别下拉：索引 → 位掩码（0 = 不限）。匹配是"按位包含"，故只需基础身份位。</summary>
    private static readonly int[] FilterCategoryMasks = { 0, 1, 2, 4, 8, 16, 32 };
    // 名称统一压到两个字：下拉宽度＝两字宽（用户 2026-11-20 口径），"指示物"缩成"指示"才不会被裁掉。
    private static readonly string[] FilterCategoryNames = { "不限", "角色", "事务", "附属", "任务", "地区", "指示" };

    /// <summary>领域下拉：索引 → 值（-2 = 不限，-1 = 无领域，0..4 = 具体领域）。</summary>
    private static readonly int[] FilterDomainValues = { -2, -1, 0, 1, 2, 3, 4 };
    private static readonly string[] FilterDomainNames = { "不限", "无", "心灵", "神圣", "星空", "死亡", "鲜血" };

    /// <summary>颜色下拉：下标 0 = 不限，下标 i&gt;0 对应枚举值 i-1（棕黄白绿灰紫蓝黑红）。</summary>
    private static readonly string[] FilterColorNames = SavedDeckFilters.ColorNames;

    /// <summary>
    /// 【2026-11-20 用户口径】类别/领域/颜色/组织 四个下拉的宽度＝**正好装下两个字**。
    /// 文字放大到 24px 后，写死的 84 会把「无」「指示物」这类文字顶出框外（用户报"文字被挤出框"）；
    /// 这里按主题字体实测两字宽 + 箭头/内边距算，配合按钮 `ClipText` 兜底，既不会溢出也不浪费横向空间。
    /// </summary>
    private static readonly int FilterOptionWidth = MeasureFilterOptionWidth();

    /// <summary>实测"两字宽 + 下拉箭头 + 样式内边距"；量不到时退回保守兜底值（宁可贵一点也不让文字溢出）。</summary>
    private static int MeasureFilterOptionWidth()
    {
        int fs = DeckFilterIcons.TextPixels;
        float twoChars = fs * 2f;
        float chrome = 40f;
        var probe = new OptionButton();
        try
        {
            probe.AddThemeFontSizeOverride("font_size", fs);
            var font = probe.GetThemeFont("font");
            if (font != null)
                twoChars = font.GetStringSize("领域", HorizontalAlignment.Left, -1f, fs).X;
            var arrow = probe.GetThemeIcon("arrow");
            int arrowMargin = probe.GetThemeConstant("arrow_margin");
            chrome = (arrow != null ? arrow.GetWidth() : 16f) + Mathf.Max(0, arrowMargin) * 2f;
            if (probe.GetThemeStylebox("normal") is StyleBox sb)
                chrome += sb.GetMargin(Side.Left) + sb.GetMargin(Side.Right);
        }
        catch (System.Exception)
        {
            // 主题还没就绪等情况：保留兜底 chrome，宽度只会略宽，不会把文字挤出框。
        }
        finally
        {
            probe.Free();
        }
        return Mathf.CeilToInt(twoChars + chrome) + 2;
    }

    /// <summary>属性输入框标签（顺序必须与 DeckFilterModel.Attr* 常量一致）。</summary>
    private static readonly string[] FilterAttrNames =
        { "调查≥", "战斗≥", "势力≥", "防御≥", "先手调查≥", "先手战斗≥", "先手势力≥" };

    /// <summary>
    /// 7 个属性的**显示顺序**（用户 2026-11-03 口径，改回"单行优先"）：
    ///   调查 · 战斗 · 势力 · 先手调查 · 先手战斗 · 先手势力 · 防御
    ///
    /// 【2026-11-03】容器由 `GridContainer(Columns=2)` 换成 <see cref="HFlowContainer"/>：
    /// 宽度够就 7 格排一行（1920 宽下实测一行）；窄分辨率 / 窗口被拉窄时**自动折成两行**，
    /// 不用按分辨率写死列数。注意：这里只决定"摆在哪一格"，`_fAttrEdits` 仍按
    /// `DeckFilterModel.Attr*` 下标存放，故取值 / 回填逻辑完全不受影响。
    /// </summary>
    private static readonly int[] FilterAttrDisplayOrder =
    {
        DeckFilterModel.AttrInvestigation,  DeckFilterModel.AttrStrength,       DeckFilterModel.AttrPower,
        DeckFilterModel.AttrFsInvestigation, DeckFilterModel.AttrFsStrength,    DeckFilterModel.AttrFsPower,
        DeckFilterModel.AttrDefense,
    };

    /// <summary>
    /// 属性输入框的**基准**最小宽度：单行塞 7 格必须比 `MkNumEdit` 默认的 44 宽一点点但不浪费。
    /// 【2026-11-20】图标/文字 ×1.5 后先取 51 → 实测单行超宽改成 46；用户仍报「防御那格换行」，
    /// 本轮把基准再收到 42，并交给 <see cref="FitAttrRowWidth"/> 按实际可用宽度动态夹紧
    /// （宽屏用 42，窄屏自动往 <see cref="AttrEditFloorW"/> 收，保证七格同行）。
    /// </summary>
    private const float AttrEditMinW = 42f;

    /// <summary>属性输入框**下限**：两位数字（24px 字）＋左右内边距，再窄就点不中、也看不清输入值。</summary>
    private const float AttrEditFloorW = 30f;

    /// <summary>
    /// 属性标签字号：2026-11-20 用户反馈偏小，随图标 ×1.5 → 20px（走 DeckFilterIcons.TextPixels）。
    /// 7 格在 HFlowContainer 里仍可折行（属性行本就是 flow），放大后可能折成两行，可接受。
    /// </summary>
    private const int AttrLabelFontSize = DeckFilterIcons.TextPixels;
    private const int PoolInset = 10;
    private const int FilterGap = 8;
    private const int FilterPadding = 10;
    private const int FilterFieldSpacing = 10;
    private const int FilterLeftColumnWidth = 360;
    private const int FilterFieldHeight = 38;
    private const int PoolFooterHeight = 50;

    private void BuildFilterPanel()
    {
        var poolPanel = GetNodeOrNull<Control>("PoolPanel");
        if (poolPanel == null)
        {
            GD.PrintErr("【DeckBuilder】找不到 PoolPanel，跳过高级筛选面板构建");
            return;
        }
        _poolScroll = poolPanel.GetNodeOrNull<ScrollContainer>("PoolScroll");

        // ---- 折叠开关行 ----
        _filterToggleBar = new HBoxContainer { Name = "FilterToggleBar" };
        _filterToggleBar.AddThemeConstantOverride("separation", 12);
        poolPanel.AddChild(_filterToggleBar);

        _filterToggleButton = new Button { Text = "▼ 高级筛选", ToggleMode = true };
        UITheme.ApplySecondaryButton(_filterToggleButton, shellFeedback: true);
        _filterToggleButton.Toggled += OnFilterToggleToggled;
        _filterToggleBar.AddChild(_filterToggleButton);
        _costBar = BuildCostBar();
        _filterToggleBar.AddChild(_costBar);

        // ---- 筛选内容（放在 ScrollContainer 里：内容过高时可滚动，保证不把卡池挤没）----
        _filterBoxScroll = new ScrollContainer
        {
            Name = "FilterBoxScroll",
            Visible = false,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        UITheme.ApplyInset(_filterBoxScroll);
        poolPanel.AddChild(_filterBoxScroll);

        var padding = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var side in new[] { "margin_top", "margin_left", "margin_right", "margin_bottom" })
            padding.AddThemeConstantOverride(side, FilterPadding);
        _filterBoxScroll.AddChild(padding);
        _filterBox = new VBoxContainer { Name = "FilterBox" };
        _filterBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _filterBox.AddThemeConstantOverride("separation", FilterGap);
        padding.AddChild(_filterBox);
        _councilFields = MkRow(FilterGap);
        _councilFields.Visible = false;
        padding.AddChild(_councilFields);
        _councilColor = MkOption(FilterOptionWidth);
        _councilOrg = MkOption(FilterOptionWidth);
        _councilPack = MkOption(FilterOptionWidth);
        _councilFields.AddChild(FilterField("颜色", _councilColor));
        _councilFields.AddChild(FilterField("组织", _councilOrg));
        _councilFields.AddChild(FilterField("卡包", _councilPack));
        _councilColor.ItemSelected += OnFilterChoiceChanged;
        _councilOrg.ItemSelected += index =>
        {
            _councilOrg.TooltipText = _councilOrg.GetItemText((int)index);
            OnFilterChoiceChanged(index);
        };
        _councilPack.ItemSelected += OnFilterChoiceChanged;

        var row1 = MkRow(FilterFieldSpacing);
        _fNameBox = MkEdit("");
        _fNameBox.TextChanged += OnFilterTextChanged;
        var nameGroup = FilterField("卡名", _fNameBox, FilterLeftColumnWidth);

        _fUniqueCheck = new CheckBox { Text = "仅独有卡" };
        UITheme.ApplyCheckBox(_fUniqueCheck);
        _fUniqueCheck.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        _fUniqueCheck.Toggled += OnFilterChoiceToggled;
        nameGroup.AddChild(_fUniqueCheck);
        row1.AddChild(nameGroup);

        _fSubNameBox = MkEdit("输入副卡名");
        _fSubNameBox.TextChanged += OnFilterTextChanged;
        row1.AddChild(FilterField("副卡名", _fSubNameBox));
        _filterBox.AddChild(row1);

        var row2 = MkRow(FilterFieldSpacing);
        _fCategoryOption = MkOption(FilterOptionWidth);
        for (int i = 0; i < FilterCategoryNames.Length; i++) _fCategoryOption.AddItem(FilterCategoryNames[i]);
        _fCategoryOption.Select(0);
        _fCategoryOption.ItemSelected += OnFilterChoiceChanged;
        row2.AddChild(FilterField("类别", _fCategoryOption, FilterLeftColumnWidth));
        _fSubCatBox = MkEdit("如 人类 / 法师");
        _fSubCatBox.TextChanged += OnFilterTextChanged;
        row2.AddChild(FilterField("子类别", _fSubCatBox));
        _filterBox.AddChild(row2);

        var row3 = MkRow(FilterFieldSpacing);
        _fDomainOption = MkOption(FilterOptionWidth);
        // 【2026-12-01 用户口径】恢复图标（2026-11-29 曾误改成纯文字）。
        //   图标统一过 SizedIcon → 30px，避免历史版直接塞 128px 原图把弹窗图标列撑爆；
        //   「不限 / 无」无对应图元仍走文字，图标列宽度由 30px 图标决定，不再白撑。
        for (int i = 0; i < FilterDomainNames.Length; i++)
        {
            int dv = FilterDomainValues[i];
            var dtex = dv >= 0 ? DeckFilterIcons.DomainIcon((MagicDomain)dv) : null;
            if (dtex != null) _fDomainOption.AddIconItem(DeckFilterIcons.SizedIcon(dtex), FilterDomainNames[i]);
            else _fDomainOption.AddItem(FilterDomainNames[i]);
        }
        _fDomainOption.Select(0);
        _fDomainOption.ItemSelected += OnFilterChoiceChanged;
        row3.AddChild(FilterField("领域", _fDomainOption));

        _fColorOption = MkOption(FilterOptionWidth);
        // 同上恢复图标：下标 i>0 对应 CardColor(i-1)（i=1 棕/中立已有图元）；仅「不限」回落文字。
        for (int i = 0; i < FilterColorNames.Length; i++)
        {
            var ctex = i > 0 ? DeckFilterIcons.ColorIcon((CardColor)(i - 1)) : null;
            if (ctex != null)
            {
                _fColorOption.AddIconItem(DeckFilterIcons.SizedIcon(ctex), FilterColorNames[i]);
                _councilColor.AddIconItem(DeckFilterIcons.SizedIcon(ctex), FilterColorNames[i]);
            }
            else
            {
                _fColorOption.AddItem(FilterColorNames[i]);
                _councilColor.AddItem(FilterColorNames[i]);
            }
        }
        _fColorOption.Select(0);
        _fColorOption.ItemSelected += OnFilterChoiceChanged;
        row3.AddChild(FilterField("颜色", _fColorOption));

        _fOrgOption = MkOption(FilterOptionWidth);
        // 组织项里「不限 / 无组织」是固定的两项，实体派系依赖索引（构建期抽出的去重组织名），
        // 索引就绪后由 RefreshOrgOptions 补齐（同样走 FillOrgOptions，只有一份构建逻辑）。
        FillOrgOptions();
        _fOrgOption.Select(0);
        // 【2026-11-29】按钮只有两字宽、长派系名会被 ClipText 裁掉 ⇒ 选中后把全名放进 tooltip，
        // 免得出现"选了却看不出是哪个组织"。
        _fOrgOption.ItemSelected += i =>
        {
            SyncOrgOptionTooltip();
            OnFilterChoiceChanged(i);
        };
        SyncOrgOptionTooltip();
        row3.AddChild(FilterField("组织", _fOrgOption));

        // 【2026-11-29 用户口径】卡包下拉（原「仅独有卡」位置）：
        //   不限 / 基础 JC / 序曲 XQ / 洛城 LC / 间奏 JZ / 帷幕 WM / 星光 XG / 传奇 CQ / 霸权 BQ / 霸回 BH
        // 值即索引文件名前缀（`CardCode.PackCodes`），匹配口径见 DeckFilterModel.PackPrefix。
        _fPackOption = MkOption(FilterOptionWidth);
        _fPackOption.AddItem(FilterPackAnyLabel);
        for (int i = 0; i < Script.IO.CardCode.PackCodes.Length; i++)
            _fPackOption.AddItem(Script.IO.CardCode.PackNames[i]);
        _fPackOption.Select(0);
        _fPackOption.ItemSelected += OnFilterChoiceChanged;
        row3.AddChild(FilterField("卡包", _fPackOption));
        _filterBox.AddChild(row3);

        // 第 4 行区：7 个属性（≥ 语义）——**单行优先**，宽度不足由 HFlowContainer 自动折行
        //   顺序：调查 · 战斗 · 势力 · 先手调查 · 先手战斗 · 先手势力 · 防御
        //   标签不再给 68px 固定宽（原 2 列网格为了上下对齐才需要），改成按字宽自适应 + 输入框收到 ~39px
        var attrFlow = new HFlowContainer { Name = "AttrFlow" };
        _attrFlow = attrFlow;
        // 格间距 12→8（2026-11-20 ×1.5 放大后 7 格单行会超宽）→ 本轮再收到 6：用户报「防御那格换行」，
        // 除了收窄输入框（AttrEditMinW 42 + FitAttrRowWidth 动态夹紧），这里也再省 12px。
        attrFlow.AddThemeConstantOverride("h_separation", 6);
        attrFlow.AddThemeConstantOverride("v_separation", 8);
        attrFlow.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        foreach (int ai in FilterAttrDisplayOrder)
        {
            var cell = MkRow(3);
            // 2026-11-20：属性标签文字改图标；保留"≥"阈值符号与 tooltip 中文名。
            var atex = DeckFilterIcons.AttrIcon(ai);
            if (atex != null)
            {
                cell.AddChild(DeckFilterIcons.MakeRect(atex));
                var ge = new Label { Text = "≥", VerticalAlignment = VerticalAlignment.Center };
                ge.AddThemeFontSizeOverride("font_size", AttrLabelFontSize);
                cell.AddChild(ge);
                cell.TooltipText = FilterAttrNames[ai];
            }
            else
            {
                var lab = MkLabel(FilterAttrNames[ai]);
                lab.AddThemeFontSizeOverride("font_size", AttrLabelFontSize);
                cell.AddChild(lab);
            }
            _fAttrEdits[ai] = MkNumEdit();
            _fAttrEdits[ai].CustomMinimumSize = new Vector2(AttrEditMinW, 0f);
            // 数字框只收 ASCII 数字。由上面的像素宽度和 FitAttrRowWidth 排布，
            // 避免中文回退字体的全宽字符把每个输入框的最小宽度撑大。
            _fAttrEdits[ai].AddThemeConstantOverride("minimum_character_width", 1);
            _fAttrEdits[ai].TextChanged += OnFilterTextChanged;
            cell.AddChild(_fAttrEdits[ai]);
            attrFlow.AddChild(cell);
        }
        _filterBox.AddChild(attrFlow);

        // 第 5 行：忠诚（显示框 + 添加 + 清空）
        var row5 = MkRow(10);
        row5.AddChild(MkLabel("忠诚", 78));
        _fLoyaltyDisplay = new HFlowContainer { Name = "LoyaltyDisplay" };
        _fLoyaltyDisplay.AddThemeConstantOverride("h_separation", 6);
        _fLoyaltyDisplay.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row5.AddChild(_fLoyaltyDisplay);
        _fAddLoyaltyButton = new Button { Text = "添加忠诚" };
        UITheme.ApplyCompactButton(_fAddLoyaltyButton);
        _fAddLoyaltyButton.Pressed += OpenLoyaltyPopup;
        row5.AddChild(_fAddLoyaltyButton);
        _fClearLoyaltyButton = new Button { Text = "清空" };
        UITheme.ApplyCompactButton(_fClearLoyaltyButton);
        _fClearLoyaltyButton.Pressed += OnLoyaltyClear;
        row5.AddChild(_fClearLoyaltyButton);
        _filterBox.AddChild(row5);

        // 面板尺寸变化时重新排布
        poolPanel.Resized += ReflowPoolTop;
    }

    /// <summary>卡包下拉第 0 项文案（＝不过滤卡包）。</summary>
    private const string FilterPackAnyLabel = "不限";

    /// <summary>
    /// 【2026-12-01 用户口径】费用档位行：`费用：[×] [0] [1] … [9] [19] 全选 反选`。
    ///
    /// 交互口径（用户原话）："费用可点击，默认全部选中，点击切换选中/不选中，搜索结果只显示选中的费用"。
    /// 实现用 `ToggleMode` 的 Button（按下态＝选中），而不是 CheckBox：一行要塞十几个档位 + 2 个操作，
    /// CheckBox 自带的方形勾选框会把这一行撑到折行。
    /// 档位按 `DeckFilterModel.CostSlotValues` 展开：无费用(-1) 排最前，0..9，再 19（卡池唯一超高档）；
    /// 10~18 卡池没有该费用的卡，不设档。数字文字换成 `Cost/` 图元（统一缩到 24px，见
    /// <see cref="DeckFilterIcons.CostSlotButtonIcon"/>），图元缺失回落数字，不静默丢信息。
    /// </summary>
    private HBoxContainer BuildCostBar()
    {
        var bar = new HBoxContainer { Name = "CostBar", Visible = false };
        bar.AddThemeConstantOverride("separation", 4);

        var label = new Label { Text = "费用", VerticalAlignment = VerticalAlignment.Center };
        label.CustomMinimumSize = new Vector2(58, 0);
        label.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        bar.AddChild(label);

        for (int i = 0; i < DeckFilterModel.CostSlotCount; i++)
        {
            int slot = i;   // 闭包捕获下标（循环变量在 C# 5+ 已是每次新实例，这里仍显式留一份便于阅读）
            int value = DeckFilterModel.CostSlotValue(slot);
            var tex = DeckFilterIcons.CostSlotButtonIcon(value);
            var btn = new Button
            {
                Icon = tex,
                // 图元缺失时的兜底仍要有文字，否则按钮变成无法辨识的空块
                Text = tex != null ? "" : DeckFilterModel.CostSlotLabel(slot),
                TooltipText = DeckFilterModel.CostSlotLabel(slot),
                ToggleMode = true,
                ButtonPressed = true,          // 默认全选
                FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = CostSlotButtonSize,
            };
            btn.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
            UITheme.ApplyCompactButton(btn);
            // 程序化改 ButtonPressed 会发 toggled ⇒ 用 _syncingFilterUi 挡住（同组织下拉的 Select）
            btn.Toggled += _ => RunCostUiChange();
            _costButtons[slot] = btn;
            bar.AddChild(btn);
        }

        var all = new Button { Text = "全选", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(44f, 32f) };
        UITheme.ApplyCompactButton(all);
        all.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        all.Pressed += () => SetAllCostUi(true);
        bar.AddChild(all);

        var invert = new Button { Text = "反选", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(44f, 32f) };
        UITheme.ApplyCompactButton(invert);
        invert.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        invert.Pressed += () => SetAllCostUi(false);
        bar.AddChild(invert);

        return bar;
    }

    /// <summary>
    /// 【2026-12-01 用户口径】按面板宽度裁费用档位：**从最高费用端开始隐藏**，直到整行放得下。
    /// 隐藏档位同步写进 <see cref="DeckFilterModel.ActiveCostSlotCount"/>，它们既不展示也不参与筛选
    /// （`CostAccepted` 对被裁掉的费用直接放行），避免出现"看不见却仍在过滤"的幽灵条件。
    /// 每次面板尺寸变化都重算（窗口拉宽后档位会自动回来）；纯像素计算，不碰 ICU / 数字格式化。
    /// </summary>
    private void FitCostBar(float availW)
    {
        if (_costBar == null || !_costBar.Visible || availW <= 1f) return;

        // 先把所有档位放回可见再量：否则上一轮隐藏的按钮不参与 GetCombinedMinimumSize，
        // 会在窗口变宽时算错（也便于统一取第一个按钮作为档位宽度基准）。
        for (int i = 0; i < _costButtons.Length; i++)
            if (_costButtons[i] != null) _costButtons[i].Visible = true;

        float sep = _costBar.GetThemeConstant("separation");
        float fixedW = 0f;
        foreach (Node ch in _costBar.GetChildren())
        {
            if (ch is not Control c || !c.Visible) continue;
            if (System.Array.IndexOf(_costButtons, c) >= 0) continue;   // 档位单独算
            fixedW += c.GetCombinedMinimumSize().X;
        }
        float slotW = _costButtons.Length > 0 && _costButtons[0] != null
            ? _costButtons[0].GetCombinedMinimumSize().X
            : CostSlotButtonSize.X;
        if (slotW <= 0f) slotW = CostSlotButtonSize.X;

        // 可见子节点 = label + fit 档 + 全选 + 反选 ⇒ separation 数 = fit + 2
        int fit = Mathf.FloorToInt((availW - fixedW - 2f * sep) / (slotW + sep));
        fit = Mathf.Clamp(fit, 0, DeckFilterModel.CostSlotCount);

        for (int i = 0; i < _costButtons.Length; i++)
            if (_costButtons[i] != null) _costButtons[i].Visible = i < fit;

        if (_filter.ActiveCostSlotCount != fit)
        {
            _filter.ActiveCostSlotCount = fit;
            WebPerfParams.Log("deck.costBar slots=" + WebSafeText.Int(fit)
                + " avail=" + WebSafeText.Int((int)availW));
            if (_filterExpanded) ScheduleFilterSearch(0f);
        }
    }

    /// <summary>用户点了某个费用档位 → 立即搜（离散操作，无需防抖）。</summary>
    private void RunCostUiChange()
    {
        if (_syncingFilterUi) return;
        ScheduleFilterSearch(0f);
    }

    /// <summary>
    /// 「全选」(selectAll=true) / 「反选」(selectAll=false)：批量改档位后立即搜。
    /// 程序化改 `ButtonPressed` 会发 `toggled` ⇒ 用 `_syncingFilterUi` 挡住，避免 7 次空搜。
    /// </summary>
    private void SetAllCostUi(bool selectAll)
    {
        bool prevSync = _syncingFilterUi;
        _syncingFilterUi = true;
        try
        {
            // 只作用于**生效**档位：被宽度裁掉的档位不展示也不参与筛选，不应被批量操作偷偷改状态
            // （否则窗口拉宽后它们会带着意外的未选状态出现）。
            for (int i = 0; i < _filter.ActiveCostSlots; i++)
            {
                if (_costButtons[i] == null) continue;
                _costButtons[i].ButtonPressed = selectAll ? true : !_costButtons[i].ButtonPressed;
            }
        }
        finally { _syncingFilterUi = prevSync; }
        ScheduleFilterSearch(0f);
    }

    /// <summary>
    /// 幂等地确保卡池检索索引已加载（只在真正用到结构化条件时调用，编号搜索零额外成本）。
    /// 失败不致命：_indexReady=false 时 <see cref="ApplyPoolFilter"/> 回退到按文件名子串过滤。
    /// </summary>
    private void EnsureIndexForStructured()
    {
        if (_indexTried) return;
        _indexTried = true;
        _indexReady = CardSearchIndex.EnsureLoaded();

        // 【索引过期告警】索引条数应与实际扫到的卡池数一致；不一致说明卡表改了但没重跑生成
        //（打包脚本每次导出前会强制重生成，这里只做运行时兜底提示，不阻断功能）。
        if (_indexReady && CardSearchIndex.Count != _allPoolPaths.Count)
            GD.PrintErr($"【DeckBuilder】卡池索引疑似过期：索引 {CardSearchIndex.Count} 条 ≠ 卡池 {_allPoolPaths.Count} 张；请重跑 CardIndexRunner");

        // 索引就绪后重建组织下拉（项来自索引里去重后的组织名）
        if (_indexReady) RefreshOrgOptions();
    }

    /// <summary>
    /// 组织下拉的**唯一**构建逻辑（初次构建与索引就绪后的重建共用）：
    ///   0 = 不限（空串）；1 = 无组织（值走 <see cref="DeckFilterModel.OrganizationNone"/>）；
    ///   之后 = 索引里去重排序后的实体派系，**一律显示中文名**。
    /// 【2026-11-29 用户口径】不再用图标项：PopupMenu 的图标列会给所有项（含纯文字项）
    /// 预留一段缩进，既显得"文字前多空格"，也把弹窗宽度白撑 34px；用户要求压缩且去掉空格。
    /// 【2026-11-21】昆仑恢复参与筛选：用户撤回"该组织不存在"的裁定，卡表里的值照原样列出。
    /// 本方法不动选中项（由调用方决定），构建期间屏蔽 `ItemSelected` 反触发搜索。
    /// </summary>
    private void FillOrgOptions()
    {
        if (_fOrgOption == null) return;

        bool prevSync = _syncingFilterUi;
        _syncingFilterUi = true;
        try
        {
            _orgOptions.Clear();
            _fOrgOption.Clear();

            _orgOptions.Add("");                       // 0 = 不限（空串代表不过滤）
            _fOrgOption.AddItem(OrgAnyLabel);           // 不限无专属图元，保留文字
            _fOrgOption.SetItemTooltip(0, "不限（不过滤组织）");

            _orgOptions.Add(DeckFilterModel.OrganizationNone);   // 1 = 无组织
            _fOrgOption.AddItem(OrgNoneLabel);           // 无组织同样无图元
            _fOrgOption.SetItemTooltip(1, "无组织（Organization 为空）");

            if (CardSearchIndex.Available)
            {
                var set = new List<string>();
                var cards = CardSearchIndex.Cards;
                for (int i = 0; i < cards.Count; i++)
                {
                    string o = cards[i].Organization;
                    if (WebSafeText.IsNullOrWhiteSpaceAscii(o)) continue;
                    if (IndexOfOrdinal(set, o) < 0) set.Add(o);
                }
                // 【Web 安全】显式序数比较器：无参 Sort() 走文化敏感路径（ICU），Web 上会 abort。
                set.Sort(System.StringComparer.Ordinal);
                for (int i = 0; i < set.Count; i++)
                {
                    _orgOptions.Add(set[i]);
                    // 【2026-12-01 用户口径】恢复 Inline 图标（源文件已白色系，不再运行时反色）。
                    // SizedIcon 压到 30px，避免历史版 128px 原图把弹窗图标列撑爆。
                    var otex = DeckFilterIcons.OrgIcon(set[i]);
                    if (otex != null) _fOrgOption.AddIconItem(DeckFilterIcons.SizedIcon(otex), set[i]);
                    else _fOrgOption.AddItem(set[i]);
                    _fOrgOption.SetItemTooltip(_fOrgOption.ItemCount - 1, set[i]);
                }
            }
        }
        finally { _syncingFilterUi = prevSync; }
    }

    /// <summary>组织下拉固定的前两项文案（「不限」「无组织」）。</summary>
    private const string OrgAnyLabel = "不限";
    private const string OrgNoneLabel = "无组织";

    /// <summary>
    /// 组织下拉的动态项：索引就绪后按去重组织名重建（见 <see cref="FillOrgOptions"/>）。
    /// 重建时尽量保留用户已选的项（含「无组织」）。
    /// </summary>
    private void RefreshOrgOptions()
    {
        if (_fOrgOption == null) return;

        int sel = _fOrgOption.Selected;
        string cur = (sel > 0 && sel < _orgOptions.Count) ? _orgOptions[sel] : null;

        FillOrgOptions();

        int restore = 0;
        if (cur != null)
        {
            int k = IndexOfOrdinal(_orgOptions, cur);
            if (k > 0) restore = k;
        }
        // 程序化 Select 在部分引擎版本/路径下也会发 ItemSelected ⇒ 挡住，
        // 否则"索引就绪后重建组织下拉"会被当成用户改条件，白搜一次（还会把页码打回第 1 页）。
        _syncingFilterUi = true;
        try { _fOrgOption.Select(restore); }
        finally { _syncingFilterUi = false; }
        SyncOrgOptionTooltip();

        WebPerfParams.Log("deck.filter orgOptions=" + WebSafeText.Int(_orgOptions.Count - 1));
    }

    /// <summary>把当前选中的组织全名写进按钮 tooltip（按钮本体只显示两字宽、会被裁）。</summary>
    private void SyncOrgOptionTooltip()
    {
        if (_fOrgOption == null) return;
        int sel = _fOrgOption.Selected;
        string cur = (sel > 0 && sel < _orgOptions.Count) ? _orgOptions[sel] : "";
        _fOrgOption.TooltipText = string.IsNullOrEmpty(cur)
            ? "组织：不限"
            : (string.Equals(cur, DeckFilterModel.OrganizationNone, System.StringComparison.Ordinal)
                ? "组织：无组织"
                : "组织：" + cur);
    }

    private static int IndexOfOrdinal(List<string> list, string v)
    {
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], v, System.StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>进屏后延迟预热索引：不阻塞 _Ready，也不让"首次结构化搜索"承担 ~170ms 的反序列化。</summary>
    private void StartIndexWarmup()
    {
        if (_indexTried) return;
        var t = new Timer { WaitTime = 0.4f, OneShot = true };
        AddChild(t);
        t.Timeout += () =>
        {
            t.QueueFree();
            EnsureIndexForStructured();
        };
        t.Start();
    }

    /// <summary>流式容器的当前最小高度（可能滞后一帧，故只用来"抵扣"，不直接当结果）。</summary>
    private static float FlowMinHeight(Control flow) => flow == null ? 0f : flow.GetCombinedMinimumSize().Y;

    /// <summary>
    /// 按可用宽度**自己算** HFlowContainer 折行后的实际高度。
    ///
    /// 为什么不能直接用 `GetCombinedMinimumSize()`：FlowContainer 的最小高度依赖自身宽度
    /// （够宽 = 1 行，窄了 = 2 行…），而"把新宽度写进去 → 重算最小高度"要等下一轮 sort，
    /// 所以刚设完父容器宽度时量到的永远是**上一帧（更窄 ⇒ 更高）**的旧值。表现出来就是
    /// 高级筛选框只长不缩、卡池拿不回省下来的那几十像素。
    /// </summary>
    private static float FlowWrappedHeight(HFlowContainer flow, float availW)
    {
        if (flow == null) return 0f;
        float hSep = flow.GetThemeConstant("h_separation");
        float vSep = flow.GetThemeConstant("v_separation");
        float lineW = 0f, lineH = 0f, total = 0f;
        bool first = true;
        foreach (Node n in flow.GetChildren())
        {
            if (n is not Control c || !c.Visible) continue;
            Vector2 ms = c.GetCombinedMinimumSize();
            if (!first && lineW + hSep + ms.X > availW)
            {
                total += lineH + vSep;   // 换行
                lineW = ms.X;
                lineH = ms.Y;
            }
            else
            {
                lineW = first ? ms.X : lineW + hSep + ms.X;
                lineH = first ? ms.Y : Mathf.Max(lineH, ms.Y);
            }
            first = false;
        }
        return total + lineH;
    }

    private static HBoxContainer MkRow(int sep = 6)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", sep);
        return h;
    }

    private static HBoxContainer FilterField(string label, Control input, int groupWidth = 0)
    {
        var field = MkRow(FilterFieldSpacing);
        field.CustomMinimumSize = new Vector2(groupWidth, 0);
        field.SizeFlagsHorizontal = groupWidth == 0 ? Control.SizeFlags.ExpandFill : Control.SizeFlags.Fill;
        field.AddChild(MkLabel(label));
        input.CustomMinimumSize = new Vector2(input.CustomMinimumSize.X, FilterFieldHeight);
        input.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        field.AddChild(input);
        return field;
    }

    private static Label MkLabel(string text, int minW = 0)
    {
        var l = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center };
        l.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        if (minW > 0) l.CustomMinimumSize = new Vector2(minW, 0);
        return l;
    }

    private static LineEdit MkEdit(string placeholder)
    {
        var e = new LineEdit { PlaceholderText = placeholder };
        UITheme.ApplyLineEdit(e);
        e.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        return e;
    }

    private static OptionButton MkOption(int minW)
    {
        var o = new OptionButton();
        UITheme.ApplySelect(o);
        // 字号统一 ×1.5：override 同时作用于按钮本体与 PopupMenu 弹出项（2026-11-20）。
        o.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        // 【2026-11-20】宽度按"两个字"收紧后，万一某语言/字体的字宽略大，也不许文字探出框外。
        o.ClipText = true;
        // 【2026-11-29 用户口径】按钮宽度固定"两字"，**不随最长项变宽**：
        //   `fit_to_longest_item` 默认 true（按钮最小宽＝最长项）⇒ 组织里「炼金师学会」这类长名
        //   会把按钮撑到 154px，整行超出卡池面板宽度、必须左右拖动。关掉后按钮只按**当前选中项**
        //   取宽，长名按 ClipText 截断（用户明确接受"显示不全"）；弹出列表仍按内容自然变宽
        //   （`OptionButton::show_popup()` 不强制弹窗宽度，见 4.5 源码）。
        o.FitToLongestItem = false;
        o.CustomMinimumSize = new Vector2(minW, 0);
        return o;
    }

    /// <summary>只允许数字的输入框（**禁用 SpinBox**：其数字格式化走 NumberFormatInfo，Web 上会 abort）。</summary>
    private static LineEdit MkNumEdit()
    {
        var e = new LineEdit { Alignment = HorizontalAlignment.Center };
        UITheme.ApplyLineEdit(e, compact: true);
        e.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        e.CustomMinimumSize = new Vector2(44, 0);
        e.TextChanged += s =>
        {
            string t = OnlyDigits(s);
            if (!string.Equals(t, s, System.StringComparison.Ordinal))
            {
                e.Text = t;
                e.CaretColumn = t.Length;
            }
        };
        return e;
    }

    /// <summary>剔除非 '0'..'9' 字符（不用 Char.IsDigit —— 会碰 Unicode 类别表）。</summary>
    private static string OnlyDigits(string s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        bool ok = true;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '0' || c > '9') { ok = false; break; }
        }
        if (ok) return s;

        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c >= '0' && c <= '9') sb.Append(c);
        }
        return sb.ToString();
    }

    private void OnFilterToggleToggled(bool pressed)
    {
        _filterExpanded = pressed;
        if (_filterToggleButton != null)
            _filterToggleButton.Text = pressed ? "▲ 收起筛选" : "▼ 高级筛选";
        if (_filterBoxScroll != null) _filterBoxScroll.Visible = pressed;
        if (_costBar != null) _costBar.Visible = pressed && !_councilMode;
        // 组织项来自索引：展开时若索引已就绪但下拉还没填充过，补一次
        if (pressed && !_councilMode) RefreshOrgOptions();
        // 等这一帧布局完成后再量内容高度
        Callable.From(ReflowPoolTop).CallDeferred();
    }

    /// <summary>
    /// 按像素重排顶部区域：FilterModeBar / SearchBox 保持原锚点，FilterToggleBar 与 FilterBox 紧随其后，
    /// PoolScroll 顶边下推（并保证可视高度 ≥ 150px，不够时让 FilterBox 内部滚动）。
    /// </summary>
    private void ReflowPoolTop()
    {
        var poolPanel = GetNodeOrNull<Control>("PoolPanel");
        if (poolPanel == null || _filterToggleBar == null || _searchBox == null) return;

        float w = poolPanel.Size.X;
        float h = poolPanel.Size.Y;
        if (w <= 1f || h <= 1f) return;   // 尚未完成布局

        float y = _searchBox.Position.Y + _searchBox.Size.Y + FilterGap;
        float width = w - 2f * PoolInset;
        if (width <= 1f) return;

        if (_filterExpanded && !_councilMode)
        {
            float costAvail = width - _filterToggleButton.GetCombinedMinimumSize().X
                - _filterToggleBar.GetThemeConstant("separation");
            FitCostBar(costAvail);
        }

        float toggleH = _filterToggleBar.GetCombinedMinimumSize().Y;
        _filterToggleBar.Position = new Vector2(PoolInset, y);
        _filterToggleBar.Size = new Vector2(width, toggleH);

        float yBoxTop = y + toggleH + FilterGap;

        // 优先保证卡池至少还能浏览一排，剩余高度由筛选区滚动。
        float poolBottom = h - (_councilMode ? PoolInset : PoolFooterHeight);
        float maxBoxH = Mathf.Max(0f, poolBottom - yBoxTop - FilterGap - 150f);

        float contentH = 0f;
        if (_filterExpanded && _councilMode)
            contentH = 2f * FilterPadding + _councilFields.GetCombinedMinimumSize().Y;
        else if (_filterExpanded)
        {
            float scrollBarWidth = _filterBoxScroll.GetVScrollBar().GetCombinedMinimumSize().X;
            float fieldWidth = Mathf.Max(1f, width - 2f * FilterPadding - scrollBarWidth);
            FitAttrRowWidth(fieldWidth);
            contentH = 2f * FilterPadding + _filterBox.GetCombinedMinimumSize().Y;
            contentH += FlowWrappedHeight(_attrFlow, fieldWidth) - FlowMinHeight(_attrFlow);
        }
        float boxH = Mathf.Min(contentH, maxBoxH);

        if (_filterBoxScroll != null)
        {
            _filterBoxScroll.Visible = boxH > 0.5f;
            _filterBoxScroll.Position = new Vector2(PoolInset, yBoxTop);
            _filterBoxScroll.Size = new Vector2(width, boxH);
        }

        float poolTop = yBoxTop + (boxH > 0.5f ? boxH + FilterGap : 0f);
        if (_poolScroll != null)
        {
            _poolScroll.AnchorTop = 0f;                            // 改像素驱动，顶部锚点归零
            _poolScroll.OffsetTop = poolTop;
            _poolScroll.OffsetBottom = poolBottom - h;
        }

        // 【G3 量化埋点】展开/收起后卡池可视高度是关键验收项（要求 ≥150px）
        WebPerfParams.Log("deck.layout panelH=" + WebSafeText.Int((int)h)
            + " toggleH=" + WebSafeText.Int((int)toggleH)
            + " filterBoxH=" + WebSafeText.Int((int)boxH)
            + " contentH=" + WebSafeText.Int((int)contentH)
            + " poolScrollH=" + WebSafeText.Int((int)(poolBottom - poolTop))
            + " expanded=" + (_filterExpanded ? "1" : "0"));
    }

    // ---------------- 忠诚条件弹窗 ----------------
    /// <summary>
    /// 【2026-11-20】把 7 个属性输入框的宽度压到**刚好能排进一行**。
    ///
    /// 背景：用户报「防御（护盾图标那一格）换行了」。硬编码宽度永远追不上窗口宽度——
    /// 1920 下 46px 够用，1600 或 Web 画布更窄时就不够，`HFlowContainer` 会静默把最后一格折下去。
    /// 做法：先把输入框统一设回基准宽，量出每格**除输入框以外**的固定开销（图元 + ≥ + 间距），
    /// 再用 `(可用宽 − 固定开销) / 格数` 反算每格可用宽度，钳到 [下限, 基准] 区间。
    /// 这样一来：宽屏保持基准宽（不会无端变窄），窄屏自动收窄到刚好一行；
    /// 只有窄到低于下限（≈两位数都放不下）时才允许折行——此时折行才是对的。
    /// 【Web 安全】只用 `GetCombinedMinimumSize` / 主题常量，不碰 ICU。
    /// </summary>
    private void FitAttrRowWidth(float availW)
    {
        if (_attrFlow == null || _fAttrEdits == null || availW <= 1f) return;

        var edits = new List<LineEdit>();
        for (int i = 0; i < _fAttrEdits.Length; i++)
            if (_fAttrEdits[i] != null) edits.Add(_fAttrEdits[i]);
        if (edits.Count == 0) return;

        // ① 基准宽量固定开销
        SetAttrEditWidth(edits, AttrEditMinW);
        float hSep = _attrFlow.GetThemeConstant("h_separation");
        float fixedW = 0f;
        int cells = 0;
        foreach (Node ch in _attrFlow.GetChildren())
        {
            if (ch is not Control cell) continue;
            cells++;
            float rest = cell.GetCombinedMinimumSize().X - AttrEditMinW;   // 扣掉输入框自身
            if (rest > 0f) fixedW += rest;
        }
        if (cells == 0) return;
        fixedW += hSep * Mathf.Max(0, cells - 1);

        // ② 反算并夹紧（留 2px 余量，避免亚像素折行）
        float per = (availW - 2f - fixedW) / edits.Count;
        float target = Mathf.Clamp(per, AttrEditFloorW, AttrEditMinW);
        SetAttrEditWidth(edits, target);

        WebPerfParams.Log("deck.filter attrRow avail=" + WebSafeText.Int((int)availW)
            + " fixed=" + WebSafeText.Int((int)fixedW)
            + " editW=" + WebSafeText.Int((int)target));
    }

    private static void SetAttrEditWidth(List<LineEdit> edits, float w)
    {
        for (int i = 0; i < edits.Count; i++)
            edits[i].CustomMinimumSize = new Vector2(w, 0f);
    }

    // ---------------- 忠诚条件弹窗 ----------------
    private void OpenLoyaltyPopup()
    {
        if (_loyaltyPopup == null) BuildLoyaltyPopup();
        _loyaltyTargetOption.Select(0);
        _loyaltyAmountEdit.Text = "";
        _loyaltyPopup.PopupCentered(new Vector2I(420, 220));   // 2026-11-20 随图标/文字 ×1.5 放大
    }

    private void BuildLoyaltyPopup()
    {
        _loyaltyPopup = new PopupPanel { Name = "AddLoyaltyPopup" };
        UITheme.ApplyPopup(_loyaltyPopup);
        AddChild(_loyaltyPopup);

        var vb = new VBoxContainer();
        vb.AddThemeConstantOverride("separation", 8);
        _loyaltyPopup.AddChild(vb);

        var title = new Label { Text = "添加忠诚条件（颜色 / 魔法领域）" };
        title.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        vb.AddChild(title);

        _loyaltyTargetOption = new OptionButton();
        UITheme.ApplySelect(_loyaltyTargetOption);
        _loyaltyTargetOption.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
        // 前 9 项 = CardColor（索引即枚举值 0..8），后 5 项 = MagicDomain（索引-9 = 枚举值 0..4）
        // 【2026-11-20】全部项加图标（与筛选下拉一致）；领域项删掉"（领域）"括号及文字。
        for (int i = 0; i < 9; i++)
        {
            var c = (CardColor)i;
            var ctex = DeckFilterIcons.ColorIcon(c);
            if (ctex != null) _loyaltyTargetOption.AddIconItem(DeckFilterIcons.SizedIcon(ctex), ColorCn[c]);
            else _loyaltyTargetOption.AddItem(ColorCn[c]);   // 仅图元缺失时回落文字（中立棕已有图元）
        }
        for (int i = 0; i < 5; i++)
        {
            var d = (MagicDomain)i;
            var dtex = DeckFilterIcons.DomainIcon(d);
            if (dtex != null) _loyaltyTargetOption.AddIconItem(DeckFilterIcons.SizedIcon(dtex), DomainCn[d]);
            else _loyaltyTargetOption.AddItem(DomainCn[d]);
        }
        _loyaltyTargetOption.Select(0);
        vb.AddChild(_loyaltyTargetOption);

        _loyaltyAmountEdit = MkNumEdit();
        _loyaltyAmountEdit.Alignment = HorizontalAlignment.Left;
        _loyaltyAmountEdit.PlaceholderText = "点数（要求 ≥）";
        vb.AddChild(_loyaltyAmountEdit);

        var row = MkRow();
        var ok = new Button { Text = "确定" };
        UITheme.ApplyPrimaryButton(ok, shellFeedback: true);
        ok.Pressed += OnLoyaltyConfirm;
        var cancel = new Button { Text = "取消" };
        UITheme.ApplySecondaryButton(cancel, shellFeedback: true);
        cancel.Pressed += () => PopupTransition.Close(_loyaltyPopup);
        row.AddChild(ok);
        row.AddChild(cancel);
        vb.AddChild(row);
    }

    private void OnLoyaltyConfirm()
    {
        int idx = _loyaltyTargetOption.Selected;
        int amount;
        if (!WebSafeText.TryParseInt(_loyaltyAmountEdit.Text, out amount) || amount <= 0)
        {
            // 非法点数：不添加，清空输入让用户重填
            _loyaltyAmountEdit.Text = "";
            return;
        }

        bool isColor = idx <= 8;
        int value = isColor ? idx : idx - 9;
        _filter.Loyalties.Add(new LoyaltyCond { IsColor = isColor, Value = value, Amount = amount });
        RefreshLoyaltyDisplay();
        PopupTransition.Close(_loyaltyPopup);
        ApplyFilterFromUi();      // 【2026-11-02】忠诚是离散操作，加完立即生效
    }

    private void OnLoyaltyClear()
    {
        _filter.Loyalties.Clear();
        RefreshLoyaltyDisplay();
        ApplyFilterFromUi();      // 【2026-11-02】清空同理
    }

    private void RefreshLoyaltyDisplay()
    {
        if (_fLoyaltyDisplay == null) return;
        foreach (var ch in new List<Node>(_fLoyaltyDisplay.GetChildren())) ch.QueueFree();

        if (_filter.Loyalties.Count == 0)
        {
            _fLoyaltyDisplay.AddChild(new Label
            {
                Text = "（未设置）",
                VerticalAlignment = VerticalAlignment.Center,
            });
            return;
        }
        foreach (var c in _filter.Loyalties)
        {
            var tex = c.IsColor
                ? DeckFilterIcons.ColorIcon((CardColor)c.Value)
                : DeckFilterIcons.DomainIcon((MagicDomain)c.Value);
            var cell = new HBoxContainer();
            cell.AddThemeConstantOverride("separation", 2);
            if (tex != null) cell.AddChild(DeckFilterIcons.MakeRect(tex));
            else
            {
                var fb = new Label   // 中立棕无图元：回落文字
                {
                    Text = c.IsColor ? ColorCn[(CardColor)c.Value] : DomainCn[(MagicDomain)c.Value],
                };
                fb.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
                cell.AddChild(fb);
            }
            var amt = new Label { Text = "≥" + WebSafeText.Int(c.Amount), VerticalAlignment = VerticalAlignment.Center };
            amt.AddThemeFontSizeOverride("font_size", DeckFilterIcons.TextPixels);
            cell.AddChild(amt);
            _fLoyaltyDisplay.AddChild(cell);
        }
    }

    /// <summary>文本类条件改动的防抖时长（与顶部搜索框一致）。</summary>
    private const float FilterDebounceSeconds = 0.25f;

    /// <summary>
    /// 高级筛选：文本类条件（卡号/副卡名/子类别/7 属性）改动 → 防抖后搜一次。
    /// 为什么要防抖：每敲一个字就重建 12 行卡池，实测单次 26–123ms（含首见卡模板加载），
    /// 连续输入会叠成肉眼可见的卡顿；250ms 停顿后再搜，实际每次输入只搜 1 次。
    /// </summary>
    private void OnFilterTextChanged(string _) => ScheduleFilterSearch(FilterDebounceSeconds);

    /// <summary>高级筛选：下拉框改动 → 立即搜（一次点击只触发一次，成本≈翻一页）。</summary>
    private void OnFilterChoiceChanged(long _) => ScheduleFilterSearch(0f);

    /// <summary>高级筛选：复选框改动 → 立即搜。</summary>
    private void OnFilterChoiceToggled(bool _) => ScheduleFilterSearch(0f);

    /// <summary>
    /// 安排一次「读条件 → 过滤 → 重绘」。
    /// `delaySeconds &lt;= 0` 立即执行；否则先取消在途的防抖（连续输入只留最后一次）。
    /// </summary>
    private void ScheduleFilterSearch(float delaySeconds)
    {
        // 程序化回填控件（RefreshOrgOptions 里的 Select）会触发 ItemSelected，不能当成用户改动
        if (_syncingFilterUi) return;
        if (_filterDebounce == null) { ApplyFilterFromUi(); return; }

        _filterDebounce.Stop();
        if (delaySeconds <= 0f) { ApplyFilterFromUi(); return; }
        _filterDebounce.Start(delaySeconds);
    }

    /// <summary>
    /// 把面板上的条件读进 `_filter`，然后重新过滤 + 重绘卡池。
    /// 【2026-11-02】取代原来的「点搜索」入口：文本改动防抖后、离散控件改动、忠诚增删都走这里。
    /// </summary>
    private void ApplyFilterFromUi()
    {
        if (_councilMode)
        {
            _searchTimer?.Stop();
            ApplyPoolFilter();
            RefreshPoolView();
            return;
        }
        if (_filterDebounce != null) _filterDebounce.Stop();   // 立即生效时顺手取消尚在计时的防抖

        // 卡名由顶部搜索框实时提供（ApplyPoolFilter 里写 _filter.KeywordQuery），本面板只管「卡名」框
        _filter.NameQuery = _fNameBox.Text ?? "";
        _filter.SubCardNameQuery = _fSubNameBox.Text ?? "";
        _filter.SubCategoryQuery = _fSubCatBox.Text ?? "";

        int ci = _fCategoryOption.Selected;
        _filter.CategoryMask = (ci >= 0 && ci < FilterCategoryMasks.Length) ? FilterCategoryMasks[ci] : 0;
        int di = _fDomainOption.Selected;
        _filter.DomainFilter = (di >= 0 && di < FilterDomainValues.Length) ? FilterDomainValues[di] : DeckFilterModel.DomainAny;

        int ci2 = _fColorOption.Selected;
        _filter.ColorFilter = (ci2 > 0 && ci2 <= 9) ? ci2 - 1 : -1;

        int oi = _fOrgOption.Selected;
        _filter.OrganizationQuery = (oi > 0 && oi < _orgOptions.Count) ? _orgOptions[oi] : "";

        // 卡包：下标 0 = 不限（空串），其余与 CardCode.PackCodes 一一对应（+1 偏移）
        int pi = _fPackOption != null ? _fPackOption.Selected : 0;
        _filter.PackPrefix = (pi > 0 && pi <= Script.IO.CardCode.PackCodes.Length)
            ? Script.IO.CardCode.PackCodes[pi - 1]
            : "";

        // 费用档位：按钮按下态即选中（全选＝该条件不启用）。只同步生效档位 —— 被宽度裁掉的
        // 档位保持默认选中，配合 ActiveCostSlotCount 让它们彻底退出筛选（不产生幽灵条件）。
        for (int i = 0; i < _filter.ActiveCostSlots; i++)
            if (_costButtons[i] != null) _filter.CostSlots[i] = _costButtons[i].ButtonPressed;

        _filter.UniqueOnly = _fUniqueCheck.ButtonPressed;

        for (int i = 0; i < DeckFilterModel.AttrCount; i++)
        {
            int v;
            bool ok = WebSafeText.TryParseInt(_fAttrEdits[i].Text, out v) && v >= 0;
            _filter.MinAttr[i] = ok ? v : -1;
        }

        ApplyPoolFilter();

        // 【短路】条件变了但命中的卡一模一样（例如把属性框从空改成 0、或下拉选了同一个值）
        // 且页码也没被重置到别的页 —— 直接跳过重绘，省掉一次 12 行重建（实测 26–123ms）。
        if (_poolPage == _lastRenderedPage && SamePathList(_poolPaths, _lastPoolPaths))
        {
            WebPerfParams.Log("deck.filter 结果集未变，跳过重绘");
            return;
        }

        RefreshPoolView();
    }

    /// <summary>两条卡池路径列表是否逐项相同（序数比较，667 项约 0.1ms，不产生分配）。</summary>
    private static bool SamePathList(List<string> a, List<string> b)
    {
        if (a == null || b == null) return false;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!string.Equals(a[i], b[i], System.StringComparison.Ordinal)) return false;
        return true;
    }
}
