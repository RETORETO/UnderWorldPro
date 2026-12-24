using System;
using System.Linq;
using System.Collections.Generic;
using Godot;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.Data.Cards;
using Script.Data.Effects;

namespace Script.UI
{
    /// <summary>
    /// 【联机战场节点·快照驱动】单机用 Arena（事件驱动），跨进程联机用 ArenaOl（快照驱动）。
    ///
    /// 布局完全复用 res://Scenes/Net/ArenaOl.tscn（从 Arena.tscn 复制，区域容器/按钮位置与单机一致），
    /// 仅驱动方式分离：
    ///  - 纯快照驱动：收到快照 → 从客户端投影（launcher.ClientZoneManager 等）取卡实例 →
    ///    重建卡 UI → 用 CardLayoutHelper 排版（与单机视觉一致）。
    ///  - 操作输入：让过/回合结束按钮 → launcher.SendIntentAs 上行意图，服务端权威结算。
    ///
    /// 与单机 Arena 完全隔离，不触碰其事件驱动逻辑。
    /// </summary>
    [GlobalClass]
    public partial class ArenaOl : Control
    {
        private IMatchClientView _matchClient;   // **视角会话**（= _seatClients[_viewSeat]）：快照/渲染/决策来源
        private int _viewSeat = 1;

        /// <summary>
        /// 【加入 BOT · 2026-11-09】**视角锁定**：联机对局固定看本方，不允许 F1/F2 切到对手。
        ///
        /// 用户口径：「（房间里加了 BOT 时）游戏逻辑基本和单人测试模式一致，但是**不能切换视角**」。
        /// 实现上不需要"只对含 BOT 的对局生效"——联机本就只有**一条**会话（`_seatClients` 里只有本座位），
        /// 切过去也拿不到对手的快照；这里把锁显式化，是为了让按键给出准确反馈（而不是"按了没反应"），
        /// 同时防止将来把 BOT 会话误注册进 `_seatClients` 后 F1/F2 变成"偷看对手手牌"。
        /// 只有本地双会话（`AttachLocalSeats`，单机测试模式）才解锁。
        /// </summary>
        private bool _viewSeatLocked;

        // ==================== 座位三件套（2026-10-27：拆变量） ====================
        // 场景：单机热座改为"本地服务器 + 同进程两条真实连接 + F1/F2 切视角"，于是
        //      "看谁（_viewSeat）"与"本次上行用谁的身份（_actingSeat）"必须显式分开：
        //        · 出牌/拖拽/按钮 → 身份 = _viewSeat（你正看谁就以谁操作）
        //        · 空格让过      → 身份 = 快照里的 PriorityPlayerId（当前行动权玩家）
        //        · 决策回包      → 身份 = ChoiceRequest.PlayerId（服务端指定的答者）
        // 为什么"只换 playerId"不行——服务端两道硬校验：
        //   · IntentHub.HandleIntent：intent.PlayerId != 该会话座位 ⇒ 判越权拒绝；
        //   · NetworkInputGateway.TryHandleResult：回包座位 != 请求座位 ⇒ **不完成等待**（对局卡死）。
        //   ⇒ 必须用"对应座位那条会话"发送，故需 _seatClients 路由表。
        /// <summary>本次上行的身份座位（默认跟随视角；仅"空格让过"期间临时改为行动权座位）。</summary>
        private int _actingSeat = 1;
        /// <summary>座位 → 会话。座位路由的唯一真源（本地联机填 1/2 两条；纯联机只填自己那条）。</summary>
        private readonly Dictionary<int, IMatchClientView> _seatClients = new Dictionary<int, IMatchClientView>();
        /// <summary>当前待答决策请求的目标座位（0 = 无挂起）。回包必须回到这条会话，否则服务端丢弃。</summary>
        private int _pendingChoiceSeat;

        private Control _p1Hand;
        private Control _p2Hand;
        private float _p1DefaultHandLeft;
        private float _p2DefaultHandLeft;
        private Control _areasContainer;
        private Control _areasContent;
        private HScrollBar _areaScroll;

        // 专用区域组件（与单机 Arena 一致）：牌库/墓地/世界牌库用各自的组件渲染，
        // 手牌用 CardUI 渲染。联机快照驱动同样复用这些组件，确保视觉与单机一致。
        private OnlineDeckZone _p1DeckZone;
        private OnlineDeckZone _p2DeckZone;
        private GraveyardZone _p1GraveZone;
        private GraveyardZone _p2GraveZone;
        private WorldDeckZone _worldDeckZone;

        private Label _phaseLabel;
        private Label _p1ScoreLabel;
        private Label _p2ScoreLabel;

        private PackedScene _cardUIScene;
        private PackedScene _areaCardUIScene;
        private PackedScene _areaSlotScene;
        private PackedScene _councilUIScene;   // 秘社卡 UI（CouncilCardUI.tscn）
        private PackedScene _stackEntryScene;  // 堆叠条目 UI（StackEntryUI.tscn）
        private List<AreaSlot> _areaSlots = new List<AreaSlot>();
        private readonly Dictionary<string, CardUI> _cardUIMap = new Dictionary<string, CardUI>();
        private readonly Dictionary<string, CouncilCardUI> _councilCardUIMap = new Dictionary<string, CouncilCardUI>();

        /// <summary>
        /// 【2026-11-04·M1】墓地卡的**独立**登记表（换区平滑移动 / 翻面专用）。
        ///
        /// 为什么不塞进 `_cardUIMap`（两条都会出事，别"统一一下"）：
        ///  ① `SyncSmoothTargets()` 会把每张卡的 `TargetPosition` 自锁成"当前 `GlobalPosition`"。
        ///     `GraveyardZone.ArrangeCards` 只写 `TargetPosition`（错位堆叠）**不写 `Position`**，
        ///     新节点 `GlobalPosition` 还是父容器原点 ⇒ 整堆墓地卡会被锁到同一点、叠成一张。
        ///  ② `FindCardUiByUid` 的用途是"清分配显示 / 命中判定"，墓地卡混进去会被当成
        ///     场上可指目标（墓地卡是 100×140 的缩略牌堆，不是战场卡）。
        ///
        /// 代价是 `CaptureSnapshotPositions` 与 `ApplyAll` 都要多遍历一张表 —— 已在两处显式列出。
        /// </summary>
        private readonly Dictionary<string, CardUI> _graveyardCardUIMap = new Dictionary<string, CardUI>();

        /// <summary>
        /// 【2026-11-04·M4】地区卡登记表（`AreaCardUI`，键＝地区实例 UID）。
        ///
        /// 与上面几张表的差别：地区卡**不是** `CardUI`，没有 `TargetPosition` 也没有归位插值，
        /// 所以不能塞进 `_cardUIMap`（`SyncSmoothTargets` 会往它身上写不存在的属性语义）。
        /// 它只服务一件事：赢取地区飞进分数区 / 新地区从世界牌堆飞入槽位。
        /// 两边（槽位内、分数区内）都往这里登记，因此"同一张地区卡换位置"两端都在表里。
        /// </summary>
        private readonly Dictionary<string, AreaCardUI> _areaCardUIMap = new Dictionary<string, AreaCardUI>();

        /// <summary>
        /// 【2026-11-06·A3】姿态账本：**以 `StableId` 为键**的"上一帧姿态"，跨 `ClearAllUI` 存活。
        ///
        /// 它取代了"上一份在场地区 uid 集合"与四套 `CardXxxOrigin` 猜测判据 —— 见 `CardPoseLedger` 类注释。
        /// 写入时机：每份快照排版完成、回跳飞行之前；读取时机：下一份快照规划迁移时。
        /// 清空时机：换视角 / 重连 / 新对局（否则会拿上一局的屏幕坐标当起点）。
        /// </summary>
        private readonly CardPoseLedger _ledger = new CardPoseLedger();
        private Control _assetContainer1, _assetContainer2;   // 资产区（P1/P2）
        private Label _assetLabel1, _assetLabel2;             // 费用池标签（费用/颜色忠诚/领域忠诚，对标单机）
        private Control _scoreContainer1, _scoreContainer2;   // 分数区（P1/P2）
        private Control _councilContainer1, _councilContainer2; // 秘社区（P1/P2）

        // ==================== 视角归一化（P1·2026-10-18） ====================
        // 目标：**自己永远在下方**（场景里的 Player1Area 一侧），对手在上方（Player2Area 一侧）。
        //
        // 做法：座位 → 界面控件 的映射只在本区块定义一次，所有"把某座位的牌摆到哪"的地方
        //      一律走 ViewCtr / AreaHalf / DeckZoneOf / GraveZoneOf / AssetCtr / ScoreCtr / CouncilCtr。
        //       本地座位=2 时整体**镜像**（座位1 用 P2 那一侧的控件，座位2 用 P1 那一侧的控件）。
        //
        // 【红线】身份判断不参与归一：`SendIntentAs(_actingSeat, ...)`、
        //        `inst.ControllerId == _viewSeat`、`IsLocalPlayer(p)`、服务端投影查询
        //        一律使用**真实座位号**，绝不能用镜像后的槽位号（否则意图会以对手身份上行）。
        private bool ViewMirrored => _viewSeat == 2;

        /// <summary>座位 → 界面控件。seat 只接受 1/2（其它值返回 null，由调用方兜底）。</summary>
        private Control ViewCtr(int seat, Control seat1Ctr, Control seat2Ctr)
        {
            if (seat == 1) return ViewMirrored ? seat2Ctr : seat1Ctr;
            if (seat == 2) return ViewMirrored ? seat1Ctr : seat2Ctr;
            return null;
        }

        /// <summary>某个争夺区槽位里，某座位该用的半边容器（P1Area=下半 / P2Area=上半，镜像后互换）。</summary>
        private Control AreaHalf(AreaSlot slot, int seat)
            => slot == null ? null : ViewCtr(seat, slot.Player1Area, slot.Player2Area);

        /// <summary>
        /// 争夺区里"这张卡该画在哪半边"的**唯一判定**。
        ///
        /// 【2026-11-06·B-1】旧写法 `inst.ControllerId == 1 ? 1 : 2` 绕过了 `CardInstance` 声明的唯一口径
        /// `EffectiveControllerId`（`ControllerId > 0 ? ControllerId : OwnerId`），而 `ControllerId == 0`
        /// 是**合法状态**（`WorldDeckManager:125` 会清 0；`ChangeController` 只接受 >0）。
        /// 端到端取证（`OpponentSeatProbeTests`）：控制者=0、归属=座位1 的卡实际挂在 `Player2Area`
        /// ⇒ 画到对手半边，换区动画的终点也跟着错。
        ///
        /// 两者都无效（连归属都没有）时**保持历史兜底（座位 2 半边）**：这条路径没有反例证据，
        /// 不借机新增行为；重点是"有归属就必须尊重归属"。
        /// </summary>
        private static int SeatForAreaHalf(CardInstance inst)
        {
            if (inst == null) return 2;
            int c = inst.EffectiveControllerId;
            return c == 1 || c == 2 ? c : 2;
        }

        private Control HandCtr(int seat) => ViewCtr(seat, _p1Hand, _p2Hand);
        private Control AssetCtr(int seat) => ViewCtr(seat, _assetContainer1, _assetContainer2);
        /// <summary>某座位对应的玩家区面板节点（场景里按"上/下"命名，镜像后需换名查）。</summary>
        private Control PlayerAreaNode(int seat)
        {
            bool useP1 = (seat == 1) ^ ViewMirrored;
            return GetNodeOrNull<Control>(useP1 ? "Player1Area" : "Player2Area");
        }
        private Label AssetLabelCtr(int seat)
            => seat == 1 ? (ViewMirrored ? _assetLabel2 : _assetLabel1)
                         : (ViewMirrored ? _assetLabel1 : _assetLabel2);
        private Control ScoreCtr(int seat) => ViewCtr(seat, _scoreContainer1, _scoreContainer2);
        private Control CouncilCtr(int seat) => ViewCtr(seat, _councilContainer1, _councilContainer2);
        private OnlineDeckZone DeckZoneOf(int seat)
            => seat == 1 ? (ViewMirrored ? _p2DeckZone : _p1DeckZone)
                         : (ViewMirrored ? _p1DeckZone : _p2DeckZone);
        private GraveyardZone GraveZoneOf(int seat)
            => seat == 1 ? (ViewMirrored ? _p2GraveZone : _p1GraveZone)
                         : (ViewMirrored ? _p1GraveZone : _p2GraveZone);
        private Label ScoreLabelOf(int seat)
            => seat == 1 ? (ViewMirrored ? _p2ScoreLabel : _p1ScoreLabel)
                         : (ViewMirrored ? _p1ScoreLabel : _p2ScoreLabel);

        /// <summary>界面用称呼：本方 / 对手（用于分数、费用池等标签文案）。</summary>
        private string SeatName(int seat) => seat == _viewSeat ? "本方" : "对手";
        private Control _stackContainer;      // 堆叠区容器
        private Label _resultLabel;           // 游戏结束结算文字（由服务端权威结果驱动）
        /// <summary>是否已展示本局结果（避免后续快照刷新把结算文字刷掉）。</summary>
        private readonly MatchSounds _matchSounds = new();
        private bool _matchResultShown;
        private Button _concedeButton;        // 投降按钮
        private ChoicePromptPanel _choicePromptPanel;   // 联机决策面板（收到 ChoiceRequest 时弹出）
        private TextEdit _commandInput;       // PM 调试命令输入（Shift+Enter 上行 DebugCommand）

        // ==================== 自动让过 / 智能让过（2026-11-04 用户需求） ====================
        // 位置：原「让过」在 ActionPanel（宽 140）里，塞不下"直到 [阶段▾] 让过"这种横排控件
        // ⇒ 按用户口径"空间不够就所有按钮一起移动到建立资产按钮附近"，运行时统一搬到
        // `Player1Area/PassActionBar`（与本方「建立资产/派遣暗藏」同一行，y=234，正好在手牌卡下沿之下）。
        // 判定一律走 `AutoPassRule`（纯函数，可 headless 单测）；本文件只负责状态机、节流与上行。
        // 口径要点：
        //  · 自动让过＝**有行动权就让过**（无条件，直到选中的阶段 / 游戏结束）；
        //  · 智能让过按栈顶控制者、阶段、下一场对抗属性和本座位可操作内容判定；
        //  · 两者互斥（**同一座位内**启用一个即关掉另一个），再次点击取消；
        //  · 【2026-11-07】状态**按座位**分开存：两个座位的开关互不干扰，按钮栏只显示当前视角那份；
        //  · **玩家要做的选择永远不跳过**：本地决策模态 / 服务端待回包期间绝不上行让过
        //    （`AutoPassRule.IsBlocked`，与空格让过共用同一套 `PassBlockedByLocalModal` 判定）。
        /// <summary>
        /// 【2026-11-07】**按座位**的自动/智能让过状态（不是全局开关）。
        ///
        /// 单人（热座）模式下一个进程挂着两个座位的会话（`_seatClients` 两条），F1/F2 只换"看谁"，
        /// 而且决策窗还会**自动切视角**（`_autoSwitchBackSeat`）。早先只有一份状态、切视角即作废 ⇒
        /// 用户实测"切过去自动让过就失效"。现在每个座位各存一份：
        ///   · Tick 逐座位推进 —— 谁持行动权、谁开着，就替谁上行（与他人视角无关）；
        ///   · 按钮栏只显示/操作**当前视角座位**那一份（<see cref="ViewAutoPass"/>）。
        /// </summary>
        private sealed class AutoPassSeatState
        {
            /// <summary>自动让过目标：<see cref="AutoPassRule.GameEndTarget"/> 或 (int)TurnPhase；-1 = 未启用。</summary>
            public int Target = -1;
            /// <summary>
            /// 【2026-11-06】终点坐标（启用时定位，之后只读）：到达/越过它即取消自动让过。
            /// 为什么不用"阶段等值"：免让过步骤（重置/恢复/移交先手）由服务端同帧自动推进，客户端快照看不到那一帧；
            /// 被规则跳过的步骤同理 —— 等值判定会永远不成立（用户实测：到了步骤也不取消）。见 `AutoPassRule.HasReachedTarget`。
            /// -1 = 尚未定位（启用时会话可能还没就绪，首个 Tick 用实时投影补定位）。
            /// </summary>
            public int ArmTurn = -1;
            public int ArmOrder = -1;
            /// <summary>智能让过是否启用。</summary>
            public bool Smart;
            /// <summary>该座位在下拉框里选的项（切走再切回来要还原显示；默认「游戏结束」）。</summary>
            public int PickerTarget = AutoPassRule.DefaultTarget;
            /// <summary>上次自动上行时对照的快照签名（回合|阶段|地区|行动权）。</summary>
            public string LastSig = "";
            /// <summary>上次自动上行让过的时间（`Time.GetTicksMsec`，毫秒）。节流用。</summary>
            public ulong LastSentAtMs;
            /// <summary>两种模式任一启用（Tick 的快速跳过判据）。</summary>
            public bool Any => Target >= 0 || Smart;
        }
        private readonly AutoPassSeatState[] _autoPassBySeat =
            { new AutoPassSeatState(), new AutoPassSeatState() };
        /// <summary>座位 → 状态（座位 1 落 0 号，座位 2 落 1 号；非法座位归 0 号）。</summary>
        private AutoPassSeatState AutoPassOf(int seat) => seat == 2 ? _autoPassBySeat[1] : _autoPassBySeat[0];
        /// <summary>当前视角座位那一份（按钮栏显示/操作的对象）。</summary>
        private AutoPassSeatState ViewAutoPass => AutoPassOf(_viewSeat);
        private Button _passButton;                  // 原「让过」（运行时从 ActionPanel 搬进按钮栏）
        private PanelContainer _autoPassGroup;       // "直到 [阶段▾] 让过"整组（高亮单位）
        private OptionButton _autoPassPhasePicker;   // 阶段下拉
        private Button _autoPassButton;              // 组内右侧「让过」（点击＝启用/取消自动让过）
        private Button _smartPassButton;             // 智能让过
        /// <summary>程序性改下拉选中项时置真，避免把"显示刷新"当成玩家改选。</summary>
        private bool _syncingAutoPassPicker;
        /// <summary>同一签名下的最小重发间隔：服务端拒绝（原子锁/待回包）时靠它自愈，又不会刷屏。</summary>
        private const double AutoPassMinIntervalMs = 1200;

        // ==================== PM 面板（P0/P1，2026-10-31） ====================
        // 图形化命令面板：点选/拖拽拼命令 + 实时预览，**命令层一个字不改**。
        // 面板唯一出口＝`OnPmExecute` → `SendPMBatch` → `DebugCommand` 意图 → 服务端
        // `PMCommandManager.TryExecuteCommand`（与 `~` 文本框完全同一条链路）。
        // 三层可见性：① 槽位描金（面板侧）② 顶部横幅（面板侧）③ 战场候选描金（本文件 `HighlightPmCandidates`）。
        private Button _settingsButton;
        private string _toolsMatchId;
        private SettingsWindow _matchSettings;
        private Script.UI.Pm.PmPad _pmPad;
        /// <summary>正在等待拾取的槽位全名（`"<cmd>/<slot>"`）；null = 未武装。</summary>
        private string _pmArmedKey;
        private Script.UI.Pm.PmSlotKind _pmArmedKind;
        private readonly List<CardUI> _pmHighlightedCards = new List<CardUI>();
        private readonly List<CouncilCardUI> _pmHighlightedCouncil = new List<CouncilCardUI>();
        private readonly List<AreaSlot> _pmHighlightedAreas = new List<AreaSlot>();

        // ==================== 联机激活交互（双击效果选择 + 场上高亮选目标） ====================
        // 效果选择/场上选目标进行期间为本地模态：拦截让过/出牌/重复双击等并发输入（服务端无待决请求，纯客户端 UI 阶段）。
        private bool _activationSelectionBusy;
        private OnlineActivationChoiceWindow _onlineChoiceWindow;   // 联机效果选择窗口（动态实例）
        private PackedScene _targetWindowScene;                     // 复用单机 TargetSelectionWindow 场景（只读，不改类）
        private TargetSelectionWindow _onlineTargetWindow;          // 场上点击高亮选目标提示窗（复用单机场景）
        // —— 场上选目标状态 ——
        private bool _activationTargetActive;
        private Script.Data.Effects.EffectData _activationTargetAbility;
        private Script.Game.Entities.CardInstance _activationTargetSource;
        private readonly System.Collections.Generic.HashSet<string> _activationLegalCardUids = new System.Collections.Generic.HashSet<string>();
        /// <summary>「事务卡需目标出牌」路径的待发卡 UID（非空表示当前选目标是为 PlayCard 服务）。</summary>
        private string _pendingPlayCardUid;
        /// <summary>「服务端选目标请求」的待回包请求（非空表示本轮选中的目标要回成 ChoiceResult，而非上行意图）。</summary>
        private Script.Net.ChoiceRequest _pendingChoiceTargetRequest;
        /// <summary>
        /// 【2026-10-30·本地热座】"为作答而借出去的视角"：自动切到答者之前记下原视角，答完还回去（0＝无待还）。
        /// 语义＝"这条决策属于对方，我把画面让给他；他答完我回到自己的场"。
        /// </summary>
        private int _autoSwitchBackSeat;
        /// <summary>
        /// 【2026-10-30】"已呈现给玩家、但还没回包"的决策所属座位（0＝无）。
        /// 用于"自动切视角"的安全阀：另一座位还有未回包的决策时不得切视角（会把它的窗顶掉、只能等超时）。
        /// 只跟踪 `ChoiceRequest` 派生的窗；调度窗等**快照驱动可再生**的提示不算，否则会误阻塞。
        /// </summary>
        private int _awaitingAnswerSeat;

        /// <summary>
        /// 【2026-11-08·6-1 第三轮】请求 → 答者座位。**回包按 `RequestId` 寻址**，不再依赖单值
        /// `_pendingChoiceSeat`。
        ///
        /// 为什么必须按请求寻址：`_pendingChoiceSeat` 是单值，每来一条请求就被覆盖。单机热座下
        /// "两条请求同时在途"以前几乎不发生，6-1（双方各自选归位顺序、服务端并行下发两包）之后是
        /// **常态**：后到那包把字段改成 P2 之后，P1 的窗点"确定"就把回包投到 **P2 的会话**；
        /// 服务端判 `SeatMismatch` 且**刻意不移除挂起**（继续等合法玩家）⇒ P1 那条 `Task` 永不完成
        /// ⇒ `Task.WhenAll` 卡住 ⇒ `HoldDecisionAsync` 的原子锁不放 ⇒ 整局不推进、**倒计时不走**。
        /// 真机日志实证：回包之后紧跟一条 `决策回包归属不符（不是本机操作）`。
        /// 🔴 座位是**请求的属性**，不是视角的属性 —— 切视角不得清空本表。
        /// </summary>
        private readonly Dictionary<string, int> _choiceSeatByRequestId = new();

        /// <summary>
        /// 【2026-11-08·6-1 第三轮】座位 → 该座位还没回包的请求条数。
        /// 供"自动切视角"安全阀与"待答座位"清理用：必须某座位**全部**请求结清，
        /// 才能认为它不再需要这个视角（单值实现下一条答完就清 0，另一条还在等 ⇒ 视角被抢走、
        /// 另一条窗的回包跟着投错座位）。
        /// </summary>
        private readonly Dictionary<int, int> _unansweredChoiceBySeat = new();

        /// <summary>「墓地行动」待打出的卡 UID（非空表示本轮地区点击是为 JC085 类「从墓地正面打出到地区」服务）。</summary>
        private string _pendingGraveyardPlayUid;
        /// <summary>【2026-11-01】本地发起的"打出需要选地区"待定卡 UID（如 JC127「选择目标地区」）：
        /// 非空 ⇒ 本轮地区点击是为"给这张卡选打出目标地区"服务，点完直接上行 `PlayCard(cardUid, areaUid, "")`。</summary>
        private string _pendingLocalPlayAreaCardUid;
        private string _pendingLocalPlayAreaTargetCardUid;
        /// <summary>服务端选目标请求中的**地区目标**集合（机动类触发：高亮地区槽位、点击地区完成选择）。</summary>
        private readonly System.Collections.Generic.HashSet<string> _activationLegalAreaUids = new System.Collections.Generic.HashSet<string>();

        // —— 【2026-09 用户口径 JC062/JC021·联机】"一个窗多选"状态（`ChoiceRequest.Kind.FieldMultiPick`）——
        /// <summary>整窗多选进行中（服务端等一次聚合回包）。</summary>
        private bool _onlineMultiPickActive;
        /// <summary>本轮多选对应的服务端请求（回包用其 RequestId）。</summary>
        private Script.Net.ChoiceRequest _onlineMultiPickRequest;
        /// <summary>已选卡 UID（有序）。</summary>
        private readonly System.Collections.Generic.List<string> _onlineMultiPickCards = new System.Collections.Generic.List<string>();
        /// <summary>已选地区 UID（至多 1 个）。</summary>
        private readonly System.Collections.Generic.List<string> _onlineMultiPickAreas = new System.Collections.Generic.List<string>();
        /// <summary>服务端下发的卡候选（全量，不随选择变化）。</summary>
        private readonly System.Collections.Generic.List<string> _onlineMultiPickCardUids = new System.Collections.Generic.List<string>();
        /// <summary>服务端下发的地区候选（全量，不随选择变化）。</summary>
        private readonly System.Collections.Generic.List<string> _onlineMultiPickAreaUids = new System.Collections.Generic.List<string>();
        /// <summary>当前**可点**的卡候选（未选满时的并集，已选中的不再列出）。</summary>
        private readonly System.Collections.Generic.List<string> _onlineMultiPickCandCards = new System.Collections.Generic.List<string>();
        /// <summary>当前**可点**的地区候选。</summary>
        private readonly System.Collections.Generic.List<string> _onlineMultiPickCandAreas = new System.Collections.Generic.List<string>();

        // —— 【2026-10-27·遏制X / NP79·2026-11-21】"场上高亮地区、左键 +1 / 右键 −1"的按地区分配状态
        //    （`ChoiceRequest.Kind.CurbMarks` 恰好 X 个 ／ `Kind.AreaAllocation` 至多 N 个至少 M 个）——
        /// <summary>本轮分配对应的服务端请求（回包用其 RequestId；null＝当前没有进行中的分配）。</summary>
        private Script.Net.ChoiceRequest _allocRequest;
        /// <summary>true＝`Amount` 是"至多"上限（`AreaAllocation`）；false＝"恰好"（遏制）。</summary>
        private bool _allocAtMost;
        /// <summary>`_allocAtMost` 时的合计下限（遏制恒 0；CQ014② 为 1）。</summary>
        private int _allocAmountMin;
        /// <summary>窗标题（遏制＝"遏制"；`AreaAllocation` 取服务端 `WindowTitle`）。</summary>
        private string _allocTitle = "分配";
        /// <summary>文案动作词（"移除"/"生成"），用于进度行与地区角标。</summary>
        private string _allocVerb = "分配";
        /// <summary>文案受事对象（"势力标志"/"指示物"），用于进度行。</summary>
        private string _allocObject = "";
        /// <summary>确认键文案（遏制＝"确认分配"）。</summary>
        private string _allocConfirmLabel = "确认分配";
        /// <summary>候选地区 UID，与请求的 `OptionUids` 同序（回包也按此顺序，便于服务端对照）。</summary>
        private readonly System.Collections.Generic.List<string> _allocAreaOrder = new System.Collections.Generic.List<string>();
        /// <summary>每地区上限（＝服务端下发的 `OptionMaxAmounts`，即该地区当前本方势力标志数）。</summary>
        private readonly System.Collections.Generic.Dictionary<string, int> _allocCaps = new System.Collections.Generic.Dictionary<string, int>();
        /// <summary>每地区**已分配**要移除的个数（0..cap，全体之和 ≤ X）。</summary>
        private readonly System.Collections.Generic.Dictionary<string, int> _allocAssigned = new System.Collections.Generic.Dictionary<string, int>();
        /// <summary>
        /// 遏制分配的**提示窗**（2026-10-30 三次用户口径："弹出的 UI 提示应该仿照 CAT1 的提示窗，
        /// 和机动选择地区的 UI 类似"）——直接复用 `TargetSelectionWindow` 的多选模式
        /// （`OpenMultiPick` + `SetMultiPick`），与机动/取地区目标**同一个窗、同一套手感**：
        /// 标题写"已移除（n/X）"、提示写"左键点击地区＝移除 1 个 · 右键＝撤销 1 个"、底部一个"确认分配"。
        ///
        /// 【为什么不再自造窗口】前两版都死在"自造窗口"上：
        ///  · ① `CurbAllocationWindow`：居中 520×420 的嵌入式子窗口，压在 `AreasContainer`（y 250~790）中段 ⇒ 点不到地区；
        ///  · ② `CurbConfirmBar`：贴底边的自造 `Control`，虽然不挡地区，但玩家根本没有"这是遏制、要分配几个"的语境。
        /// 复用提示窗后，**分配仍只在场上**（点击由 `_Input` 的遏制分支接管，与机动同一条命中链路）。
        /// </summary>
        private TargetSelectionWindow _allocWindow;
        /// <summary>「支付/横置」二选一窗口（JC068 准备维护；联机专用窗口，不本地结算）。</summary>
        private OnlinePayOrTapWindow _onlinePayOrTapWindow;
        /// <summary>「触发排序」窗口（联机专用；逐次入堆叠会多轮请求，窗口按 OrderContextId 复用）。</summary>
        private OnlineTriggerOrderWindow _onlineTriggerOrderWindow;
        /// <summary>当前排序窗口的上下文 id（服务端 OrderContextId；变化＝新一轮排序，需重建窗口）。</summary>
        private string _triggerOrderContextId;
        /// <summary>
        /// 本轮（当前 OrderContextId 下最新一轮）触发排序请求。
        /// 同一 ctx 会连发多轮（每次入堆叠一轮，各轮 RequestId 不同），回包必须用**最新一轮**的 RequestId，
        /// 否则新轮次的入堆叠/完成回包会挂到已完成的旧请求上而被服务端丢弃。
        /// </summary>
        private Script.Net.ChoiceRequest _onlineTriggerOrderCurrentRequest;
        /// <summary>联机专用排序窗口场景缓存。</summary>
        private PackedScene _triggerOrderWindowScene;

        // —— 角色卡「拖拽箭头激活」状态（复刻单机 CardDragController.TryBeginActivateDragAt/EndActivateDrag 手势） ——
        private Control _arrowLayer;
        private PackedScene _stackArrowScene;
        private CardUI _activateDragSource;                           // 激活拖拽源卡 UI
        private Script.Data.Effects.EffectData _activateDragAbility;  // 源卡首个可激活能力（与单机 GetActivatingAbility 一致）
        private StackArrow _activateArrow;                            // 拖拽中的箭头
        private StackArrow _handTargetArrow;
        private Vector2 _handTargetPointer;
        private readonly List<CardUI> _activateHighlighted = new List<CardUI>();
        private readonly HashSet<string> _activateLegalUids = new HashSet<string>();
        /// <summary>【2026-10 用户口径·JC108】本次激活拖拽期间鼠标**离开过来源卡**（＝确实拖动了）：
        /// 来源卡自身是合法目标（`Target.CanTargetSelf`）时，"拖出去再松回本卡身上"＝指定自身为目标；
        /// 原地单击（从未离开）仍按取消处理。与单机 `CardDragController._activateLeftSource` 同一口径。</summary>
        private bool _activateLeftSource;

        // —— 服务端拒绝提示（G4）：联机提示窗 + 模态标记 ——
        private OnlineNoticeWindow _noticeWindow;
        private bool _noticeWindowOpen;

        // —— 【A0·2026-10-29】决策回包待确认表 ——
        // 口径：关窗**不等**回执（乐观 UI），这里只记"我发过哪些、还没听到结果"，
        // 收到 `ChoiceAck` 就划掉；`Ok == false` 才提示。表为空＝没有悬案，不需要任何计时器。
        // 有上限：回执丢失（旧服务端/丢包）时不无限增长，超限整体清空即可（丢的只是诊断信息）。
        private readonly HashSet<string> _awaitingChoiceAck = new HashSet<string>();
        private const int MaxAwaitingChoiceAck = 64;

        /// <summary>【测试观测口】累计收到"回包被服务端拒绝"的次数（`Rejected` 可见性断言用）。</summary>
        public int ChoiceRejectNoticeCount { get; private set; }

        /// <summary>【测试观测口】最近一次拒绝原因（`ChoiceAck.Reason`），无拒绝时为 null。</summary>
        public string LastChoiceRejectReason { get; private set; }

        /// <summary>【测试观测口】仍在等待回执的 `RequestId` 数。</summary>
        public int AwaitingChoiceAckCount => _awaitingChoiceAck.Count;

        // ==================== 卡牌飞行投影层（2026-11-04·M2） ====================
        /// <summary>牌库进出（抽牌起飞 / 洗回塞回牌堆）的飞行层；按需创建，挂在战场根下。</summary>
        private CardFlyLayer _flyLayer;
        private readonly List<GhostCard> _publicMoveGhosts = new();

        /// <summary>
        /// 【WM045·2026-12-08】一次"暗藏者洗混"的**匿名**呈现数据。
        ///
        /// `CovertShuffleSnap` 只公布"哪个地区、哪位玩家、几张"，**不含任何卡牌身份**（服务端契约）。
        /// 旧实现等快照应用完才去读节点坐标，而那时原节点已经被重建到**洗后的新槽位**：
        ///  · 起点＝新位置 ⇒ 动画是"从新位置聚拢再散回新位置"，看不到位移；
        ///  · 更糟的是聚拢前双方就已经看到洗后的排列（用户报障的"洗混动画过早应用新排列"）。
        /// 因此把"洗混前的视觉槽位"在**应用快照之前**抓下来，随条目一起入队：
        /// 动画只按这组旧坐标 + 权威新坐标演出，映射关系不进入任何报文。
        /// </summary>
        private sealed class PendingCovertShuffle
        {
            public CovertShuffleSnap Snap;
            public readonly Dictionary<string, Vector2> From = new Dictionary<string, Vector2>();
        }

        private readonly Queue<PendingCovertShuffle> _covertShuffles = new Queue<PendingCovertShuffle>();

        // ==================== 淡入淡出驱动（2026-11-04·M3） ====================
        // 用途只有两处，但都不适合塞进被驱动的节点里：
        //  · 堆叠条目**刚结算完就凭空消失**（`RefreshStackUI` 原本直接 QueueFree）；
        //  · cat-2 结附/封印**刚贴上去就凭空消失**（`LayoutAttachmentRelative` 直接 Visible=false）。
        // 不放进 `CardUI`/`StackEntryUI` 的原因：这两个类被大量测试与既有逻辑当"纯显示节点"，
        // 给它们加时间轴状态会污染 `_Process` 的既有分支（`CardUI` 的 Scale 还被悬停/翻面抢）。
        private enum UiFadeMode { FadeOutFree, CollapseHide, FadeIn, StackRetire }

        private sealed class UiFadeJob
        {
            public Control Node;
            public UiFadeMode Mode;
            public float T;
            public float Duration;
            public Vector2 ScaleFrom;
            public Vector2 ScaleTo;

            /// <summary>【C1】折叠淡出的**起始不透明度**。接续一段被打断的折叠时必须从当前透明度继续，
            /// 否则会先"啪"回到不透明再重新淡下去。</summary>
            public float AlphaFrom;

            /// <summary>【S7b】退场条目的起飞位置（`StackRetire` 的上浮漂移基准；其它模式不用）。</summary>
            public Vector2 PosFrom;
        }

        private readonly List<UiFadeJob> _uiFades = new List<UiFadeJob>();

        /// <summary>淡出/淡入时长：一致性比长度更重要，0.14s 刚好"看得出是过渡"但不拖节奏。</summary>
        private const float UiFadeDuration = 0.14f;

        /// <summary>
        /// 【2026-11-07·S7b】堆叠条目**退场**（结算出栈）的时长：单独一档，比常规淡出长一倍。
        ///
        /// 0.14s 的纯透明度变化在真机上读作"条目忽然没了"——用户报"没明显效果"。
        /// 结算出栈是一次**语义事件**（这条效果用完了），值得慢一点、带上一点位移，
        /// 让眼睛能跟住"是哪一条走了"。0.28s 与 `CardFlyLayer` 的感知档位接近但更短（它不是位移动作）。
        /// </summary>
        internal const float StackRetireDuration = 0.28f;

        private const float StackRetireDrift = 18f;
        private const float EffectRetireScale = 1.12f;

        /// <summary>
        /// 【2026-11-06·B3】cat-2 折叠进宿主的时长。
        ///
        /// 不能沿用 0.14s：这条过渡要**看得见位移**（从卡原来的位置吸附到宿主身上），
        /// 而 `CardUI` 的归位插值是指数收敛（`ReturnSpeed=0.11` ≈ 1.1s 到 epsilon）。
        /// 0.14s 只走掉约 55% 行程就淡没了 ⇒ 观感仍是"闪一下"。0.3s ≈ 走掉 80%，读得出方向。
        /// </summary>
        private const float UiCollapseHideDuration = 0.30f;

        /// <summary>本轮重建可用的起点表（`LayoutAttachmentRelative` 判"这张卡上一帧是否可见"要用）。</summary>
        private Dictionary<string, CardPose> _animPoses;

        // ==================== 堆叠区（对齐单机：卡面/效果文本/地区卡面/箭头） ====================
        private readonly Dictionary<StackEntryUI, Script.Game.Entities.StackEntry> _stackEntryUIMap
            = new Dictionary<StackEntryUI, Script.Game.Entities.StackEntry>();
        private readonly List<StackEntryUI> _stackRows = new();
        private readonly Dictionary<StackEntryUI, List<StackArrow>> _stackArrows = new();
        private readonly Dictionary<ArrowTargetKey, Vector2?> _stackTargetCenters = new();
        private readonly List<Vector2> _stackTargetScratch = new();

        // ==================== 快照应用队列（应用时机与表现层事件源） ====================
        // 到达即入队（同帧多份自动合并）；真正应用时机由 _Process 决定：
        //  - 本地交互/动画进行中可延后（有上限，避免长期不同步）；
        //  - 应用前用 SnapshotDiff 对比"上一份已应用快照"，把差异指令交给表现层（动画的触发源）。
        private readonly Script.Net.SnapshotApplicationQueue _snapshotQueue = new Script.Net.SnapshotApplicationQueue();
        private readonly Queue<ChoiceRequest> _choicesAwaitingPresentation = new();
        private double _snapshotDeferTimer;
        private const double SnapshotMaxDeferSeconds = 1.5;

        /// <summary>
        /// 【2026-11-06·A7】一次"产生了飞行"的快照应用后，暂停消费队列的帧数。
        ///
        /// 病根：服务端一次操作连推两份快照（意图 ack + 结算收尾），**隔一帧**到达客户端；
        /// 而 Godot 的 `_Process` 是父先子后 ⇒ 快照 A 让卡回跳起点后，下一帧 `ArenaOl._Process`
        /// 先用 B 的 `ClearAllUI` 把节点销毁，`CardUI._Process` 一次都没轮到（真机日志：
        /// `[追踪中断] 剩余帧=60 序列=[]`）。结果所有换区动画在真机上是**零帧**。
        ///
        /// 队列自身的"同帧合并"挡不住这个：那两份**不在同一帧**到达。
        ///
        /// 取 8 帧（约 130ms @60fps）：足够让一段飞行渲染出可见位移，
        /// 又不至于让"连续多份快照"累计出可感知的同步延迟。
        /// **只在确实产生了飞行时才冷却** —— 纯数值更新（伤害/势力角标）不冷却，同步零延迟。
        /// </summary>
        private int _snapshotCooldownFrames;
        private const int SnapshotFlyingCooldownFrames = 8;
        private double _flightCooldownAge;
        private const int LongStackDepth = 12;

        // 堆叠连续结算时，低帧率下固定等待八帧可能超过一秒。
        // 至少给子节点一次完整的移动机会，之后按 60 Hz 下原本的时长封顶。
        internal static bool WaitForSnapshotFlight(ref int remaining, ref double age, double delta, int stackDepth)
        {
            if (remaining <= 0) return false;
            bool first = remaining == SnapshotFlyingCooldownFrames;
            age = (first ? 0 : age) + delta;
            remaining--;
            if (first || stackDepth < LongStackDepth || age <= SnapshotFlyingCooldownFrames / 60.0) return true;
            remaining = 0;
            return false;
        }

        /// <summary>是否打印每帧表现层差异摘要（调试用；默认关闭，`--wp-animlog` 打开）。</summary>
        public bool VerbosePresentation { get; set; } = false;

        /// <summary>
        /// 【2026-11-07·R1】重建耗时打点开关（命令行 `--wp-timing`）。
        /// 打开后每份快照打印 **清空 / 排版 / 写账本 / 动画接线** 四段微秒耗时 + 重建节点数。
        /// **只读时间、不改变任何判定** —— R2（增量重建）是否值得做，靠这四段数字决定，
        /// 而不是靠"感觉卡了一下"。
        /// </summary>
        public bool TimingLogEnabled { get; set; } = false;

        /// <summary>
        /// 【2026-11-07·R1b】细分打点开关（命令行 `--wp-timing2`）：把"排版"那一段再拆成
        /// 手牌/墓地·资产/牌库/地区/争夺区/秘社·附属·堆叠·角标/世界牌堆/ArrangeAll/自锁，
        /// 并单列 `ClearAllUI` 里 `QueueFree` 的节点数。
        ///
        /// 为什么需要：第一版只分了四段，实测"排版"恒定 ≈1.77s（17 张与 36 张**一模一样**）——
        /// 这是一个**与卡数无关的固定开销**，恰好说明 4-1（按区域增量重建）未必能解决它。
        /// 要判断 4-1 值不值得做，必须先把这 1.77s 归到具体子步骤上。
        /// </summary>
        public bool TimingVerboseEnabled { get; set; } = false;

        /// <summary>
        /// 【2026-11-06·A1】动画取证开关（命令行 `--wp-animlog`）。
        /// 打开后会额外打印：每份快照走了"重建"还是"只刷外观"、每条抽牌/宿主/堆叠起点的识别结果与锚点、
        /// 以及 `CardMoveAnim.ApplyAll` 逐卡的 from/goal/门禁 flags —— 用来把"没飞"拆成
        /// "没识别 / 锚点为 0 / 门禁挡住 / 距离不足"，不必再靠猜。
        /// </summary>
        public static bool AnimLogEnabled { get; private set; }

        /// <summary>最近一次快照差异的表现层摘要（如 "add=1 move=2 stack=1"），供调试/观测。</summary>
        public string LastPresentationSummary { get; private set; } = "";

        // ==================== 联机拖拽（出牌/派遣暗藏/建立资产） ====================
        // 联机为快照驱动：拖拽结束不本地移动卡，只上行对应意图；服务端权威裁决后靠快照回显。
        // 蒙版模式：DeployCovert=派遣暗藏（需落到己方争夺区），EstablishAsset=建立资产（拖出即建立）。
        private enum MaskMode { None, DeployCovert, EstablishAsset }

        /// <summary>
        /// 【2026-11-07·用户口径】蒙版模式**按座位隔离**（与自动/智能让过的 `_autoPassBySeat` 同一套口径）：
        /// 热座下 P1 开着"建立资产"、你按 F2 切到 P2，P2 应该是干净的（无蒙版 / 无绿紫高亮 / 无提示窗）；
        /// 再按 F1 切回来，P1 的蒙版仍在。切视角**只换显示，不作废旧座位那一份状态**。
        ///
        /// 实现上写成一个**属性**而不是字段：全类 20 余处读写 `_maskMode` 无需改动，
        /// 每次读写自动落到"当前视角座位"那一格；纯联机只有一条连接、切不动视角，
        /// 行为与原单字段实现完全一致。
        /// </summary>
        private readonly MaskMode[] _maskBySeat = { MaskMode.None, MaskMode.None };
        private MaskMode _maskMode
        {
            get => _maskBySeat[_viewSeat == 2 ? 1 : 0];
            set => _maskBySeat[_viewSeat == 2 ? 1 : 0] = value;
        }

        /// <summary>按座位读蒙版模式（1/2 以外的值按 1 处理）。</summary>
        private MaskMode MaskOf(int seat) => _maskBySeat[seat == 2 ? 1 : 0];

        /// <summary>
        /// 【2026-11-07·用户口径】最近一次"蒙版类"上行（派遣暗藏 / 建立资产）的意图 id 与座位。
        /// **只用于回执兜底**：退出本身在 `SendPlayIntent` 之后**立刻**发生、不等回执；
        /// 服务端若真回了拒绝回执，`OnClientIntentRejected` 用这个 id 比对后**再退一次**（幂等）。
        /// 进入蒙版时清空 —— 否则玩家关掉重开后，一条迟到的旧回执会把新蒙版误关。
        /// </summary>
        private string _maskUplinkIntentId;
        private int _maskUplinkSeat;

        /// <summary>
        /// 【2026-11-15】最近一次"**被动悬浮检视**"上行（`InspectByHover`）的意图 id。
        /// 悬浮预览是**看**不是**做**：服务端可能因为"授权刚失效（监控员被横置/移出地区）"而合法拒绝，
        /// 这种拒绝不该弹模态窗打断玩家（旧实现会弹「操作被服务端拒绝：当前没有悬浮检视许可」）。
        /// `OnClientIntentRejected` 用这个 id 比对后**只记日志**、不再弹窗。
        /// </summary>
        private string _inspectUplinkIntentId;

        /// <summary>测试观测：某座位当前的蒙版模式名（`None` / `DeployCovert` / `EstablishAsset`）。
        /// 用显式 switch 而不是 `Enum.ToString()`：后者走元数据反射，Web 导出下没必要冒这个险。</summary>
        public string MaskModeForSeatForTest(int seat) => MaskOf(seat) switch
        {
            MaskMode.DeployCovert => "DeployCovert",
            MaskMode.EstablishAsset => "EstablishAsset",
            _ => "None",
        };
        private Button _deployCovertBtn;   // 派遣暗藏按钮（缓存以统一刷新高亮）
        private Button _establishAssetBtn; // 建立资产按钮（缓存以统一刷新高亮）
        private Control _localHand;      // 本地玩家手牌容器（拖拽来源）
        private int _localHandOwner;     // 本地玩家号（与 _viewSeat 一致，拖拽时校验）

        // 【2026-11-07·用户口径】蒙版模式的三层视觉补齐：
        //   ① 操作提示窗（复用 `TargetSelectionWindow` 场景的"只读提示"形态：无按钮、关不掉）；
        //   ② 争夺区槽位的落点描边（建立资产=绿 / 秘密派遣=紫）；
        //   ③ 建立资产额外给"己方资产区"描一个绿框。
        // 开合**只有一条路径**：进入蒙版显示、退出蒙版（含拖拽落地/非法落点取消）或完成操作隐藏
        // —— 与手牌灰/绿蒙版同源（见 `ToggleMask` / `ExitOnlineMask`），不会出现"提示还在但高亮没了"。
        private TargetSelectionWindow _maskHintWindow;
        /// <summary>己方资产区的绿色描边框（懒创建，挂在资产容器下，不吃鼠标）。</summary>
        private Panel _assetMaskFrame;
        /// <summary>绿色（建立资产）：地区卡描边 & 手牌蒙版共用的色系。</summary>
        private static readonly Color MaskGreen = new Color(0.25f, 0.95f, 0.35f);
        /// <summary>紫色（秘密派遣）。</summary>
        private static readonly Color MaskPurple = new Color(0.78f, 0.5f, 1f);

        // 【2026-10-19 回退】对手手牌**恢复常规平铺**（逐张牌背并排）。
        // 用户口径：「对手手牌区域的折叠效果不好，对手手牌的折叠UI回退」——
        // P4 决策 7 的「一张牌背 + ×N 角标 + hover 展开」在实战里读不出手牌量，故整段移除：
        //  · 不再压成一摞（`LayoutPile` / `LayoutCompactBacks`），也不再挂 `CardCountBadge` 数量角标；
        //  · 不再有"展开/收起"状态位与每帧矩形轮询（`ArrangeChildren` 直接均匀平铺）。
        // 牌背占位也随之恢复 `SuppressHoverLift=false`，重新走 P5 的手牌上浮。
        // `CardLayoutHelper.LayoutPile` / `LayoutCompactBacks` 两个几何函数**保留**（有单测锁定、
        // 且将来仍可能要"叠一摞"的语义），只是当前无调用点。

        /// <summary>
        /// 争夺区（AreaZone 桶）实际渲染出的角色卡 UI，按容器登记。
        /// 【2026-10 修复】作为"争夺区统一平铺序列"的角色侧来源，替代原先
        /// "遍历容器子节点 + `!IsAttached && !IsSeal`" 的过滤写法 —— 该写法会把「形态角色」
        /// （SyncFormZone/MoveFormZone 迁入争夺区后仍保持 IsAttached=true，如 JC027"它仍然是附属"）
        /// 从序列里剔除，导致它停留旧位并与地区附属完全重叠、其它卡随之整体位移（横置卡错位）。
        /// 与单机 `_areaCardUIs`（争夺区 UI 全集、无过滤）同构。
        /// 每次 RebuildAreaZoneCards 开头清空重填。
        /// </summary>
        private readonly System.Collections.Generic.Dictionary<Control, System.Collections.Generic.List<Control>>
            _areaRoleGroups = new System.Collections.Generic.Dictionary<Control, System.Collections.Generic.List<Control>>();

        private PhaseBanner _phaseBanner;
        private readonly Dictionary<Window, bool> _phaseInputWindows = new();
        private bool _phaseInputRestricted;
        private bool _phaseButtonHasPointer;
        internal bool EnablePhaseBanner { get; set; } = DisplayServer.GetName() != "headless";
        internal PhaseBanner ActivePhaseBanner => _phaseBanner;
        private bool PhaseInputLocked => _phaseBanner?.IsPlaying == true;

        private void ObservePhase(GameSnapshot snap)
        {
            if (!EnablePhaseBanner) return;
            if (_phaseBanner == null)
            {
                _phaseBanner = new PhaseBanner();
                AddChild(_phaseBanner);
                _phaseBanner.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            }

            if (!_phaseBanner.Observe(snap)) return;
            // 牌面更新可能被飞行动画延后，推进声必须随横幅入场，出队时不再重复。
            if (!_matchResultShown && _matchSounds.Choose(_snapshotQueue.Latest, snap, bannerOnly: true) == GameSfx.Phase)
                GameSfx.Play(GameSfx.Phase);
            if (_phaseInputRestricted) return;
            _phaseInputRestricted = true;
            if (GodotObject.IsInstanceValid(_historyDragSource) && _historyDragSource.IsDragging)
                _historyDragSource.CancelDrag();
            ClearHandDragTargetHighlights();
            UpdateHandTargetArrow();
            if (_activateDragSource != null) CancelOnlineActivateDrag();
            GetViewport().GuiCancelDrag();
            if (_autoPassPhasePicker != null)
                PopupTransition.Close(_autoPassPhasePicker.GetPopup());
            RefreshAutoPassButtons();
            foreach (var node in FindChildren("*", "Window", true, false)) LockPhaseWindow(node);
            GetTree().NodeAdded += LockPhaseWindow;
        }

        private void LockPhaseWindow(Node node)
        {
            if (node is not Window window) return;
            // 设置及其下拉菜单只修改客户端偏好，连续切阶段时也保留输入。
            if (_matchSettings != null && (window == _matchSettings || _matchSettings.IsAncestorOf(window))) return;
            if (_phaseInputWindows.TryAdd(window, window.GuiDisableInput)) window.GuiDisableInput = true;
        }

        private void ReleasePhaseInput()
        {
            if (!_phaseInputRestricted) return;
            _phaseInputRestricted = false;
            _phaseButtonHasPointer = false;
            GetTree().NodeAdded -= LockPhaseWindow;
            foreach (var (window, wasDisabled) in _phaseInputWindows)
                if (GodotObject.IsInstanceValid(window))
                    window.GuiDisableInput = wasDisabled;
            _phaseInputWindows.Clear();
            RefreshAutoPassButtons();
        }

        internal bool AllowsPhasePassInput(InputEvent input)
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
            {
                if (click.Pressed)
                    _phaseButtonHasPointer = IsOverPhaseEnabledButton(click.Position);
                else
                {
                    bool wasPressed = _phaseButtonHasPointer;
                    _phaseButtonHasPointer = false;
                    return wasPressed || IsOverPhaseEnabledButton(click.Position);
                }
                return _phaseButtonHasPointer;
            }
            return input is InputEventMouseMotion motion
                && (_phaseButtonHasPointer || IsOverPhaseEnabledButton(motion.Position));
        }

        private bool IsOverPhaseEnabledButton(Vector2 viewportPosition)
        {
            return Hits(_autoPassButton) || Hits(_smartPassButton) || Hits(_pmPad?.EntryButton)
                || Hits(_historyDrawer?.EntryButton) || Hits(_settingsButton);

            bool Hits(Button button) => GodotObject.IsInstanceValid(button) && button.IsVisibleInTree()
                && !button.Disabled && new Rect2(Vector2.Zero, button.Size)
                    .HasPoint(button.GetGlobalTransformWithCanvas().AffineInverse() * viewportPosition);
        }

#if GODOT_WEB
        internal bool StageLocalOpening { get; set; }

        // 本地开局期间启动器暂停投递，战场仍禁用。仅准备首快照的静态分区，
        // 不出队、不提交动画账本，最后仍由正常快照流程统一排版和恢复交互。
        private GameSnapshot _openingSnapshot;
        private int _openingPart;

        internal bool BeginOpeningLayer()
        {
            if (!StageLocalOpening || ForceFullRebuild || _partHistoryReady ||
                _snapshotQueue.Applied != null || !_snapshotQueue.HasPending ||
                _matchClient?.ClientZoneManager == null) return false;
            _openingSnapshot = _snapshotQueue.Latest;
            _openingPart = 0;
            return _openingSnapshot != null;
        }

        internal bool PrepareOpeningLayer()
        {
            if (_openingSnapshot == null || !ReferenceEquals(_openingSnapshot, _snapshotQueue.Latest))
            {
                InvalidatePartHistory();
                return false;
            }
            ulong start = Time.GetTicksUsec();
            try
            {
                var zone = _matchClient.ClientZoneManager;
                // 小分区共用一帧，重分区结束即让出。只为可见手牌补预热，不等网络卡图。
                do
                {
                    switch (_openingPart++)
                    {
                        case 0:
                            int wanted = 0;
                            foreach (var instance in zone.GetZoneCards(CardZone.Hand, _viewSeat))
                                if (instance != null && !instance.IsHidden && instance.PlayerTemplate != null)
                                    wanted++;
                            while ((_cardReserve?.GetChildCount() ?? 0) < Math.Min(7, wanted))
                            {
                                ReserveCard();
                                if (Time.GetTicksUsec() - start >= 5000) break;
                            }
                            break;
                        case 1:
                            ClearAllUI();
                            _partSig.Clear();
                            _rebuiltUids.Clear();
                            RebuildHandPart(RebuildPart.Hand1, 1, zone.GetZoneCards(CardZone.Hand, 1), true);
                            break;
                        case 2:
                            RebuildHandPart(RebuildPart.Hand2, 2, zone.GetZoneCards(CardZone.Hand, 2), true);
                            BeginPart(RebuildPart.Council, SigCouncil(_openingSnapshot), true);
                            RebuildCouncils(_openingSnapshot);
                            // Reuse the visible hand views while the opening overlay is up. The first
                            // committed snapshot still applies complete traits, reasons and choices.
                            if (_openingSnapshot.View?.ActionCues is { Count: > 0 } offers)
                                foreach (var (uid,ui) in _cardUIMap)
                                    if (ui?.Instance is { CurrentZone:CardZone.Hand, IsHidden:false } &&
                                        offers.TryGetValue(uid,out var bits))
                                        ui.SetCue(new CardCue(bits),projectedActions:true);
                            break;
                        case 3:
                            var areas = _matchClient.ClientAreaManager?.GetOrderedAreaInstances();
                            BeginPart(RebuildPart.Areas, SigAreas(areas), true);
                            RebuildAreas(areas);
                            break;
                        default:
                            // 其余分区仍无签名，将在正常重建时补齐。
                            _partHistoryReady = true;
                            _openingSnapshot = null;
                            return false;
                    }
                } while (Time.GetTicksUsec() - start < 5000);
                return true;
            }
            catch (Exception e)
            {
                // 预建失败也要放行开局，下一帧走整桌重建。
                InvalidatePartHistory();
                GD.PushWarning($"[ArenaOl] 开局预建失败，回退完整重建：{e.Message}");
                return false;
            }
        }
#endif

        public override void _Ready()
        {
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using var readyAudit = new FrameAuditSpan("audit.ready");
#endif
            WebDiagnostics.Mark("arena.enter");
            _cardUIScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");

            _p1Hand = GetNodeOrNull<Control>("Player1Area/HandContainer");
            if (_p1Hand != null) _p1Hand.OffsetBottom = 264; // 下沿 230，留出底部操作栏
            _p2Hand = GetNodeOrNull<Control>("Player2Area/HandContainer");
            _p1DefaultHandLeft = _p1Hand?.OffsetLeft ?? 0;
            _p2DefaultHandLeft = _p2Hand?.OffsetLeft ?? 0;
            _areasContainer = GetNodeOrNull<Control>("CenterArea/AreasContainer");
            BuildAreaViewport();
            _p1DeckZone = GetNodeOrNull<OnlineDeckZone>("Player1Area/DeckZone");
            _p2DeckZone = GetNodeOrNull<OnlineDeckZone>("Player2Area/DeckZone");
            _p1GraveZone = GetNodeOrNull<GraveyardZone>("Player1Area/GraveyardZone");
            _p2GraveZone = GetNodeOrNull<GraveyardZone>("Player2Area/GraveyardZone");
            _worldDeckZone = GetNodeOrNull<WorldDeckZone>("CenterArea/WorldDeckZone");
            _assetContainer1 = GetNodeOrNull<Control>("Player1Area/AssetContainer");
            _assetContainer2 = GetNodeOrNull<Control>("Player2Area/AssetContainer");
            _assetLabel1 = GetNodeOrNull<Label>("Player1Area/AssetContainer/AssetLabel");
            _assetLabel2 = GetNodeOrNull<Label>("Player2Area/AssetContainer/AssetLabel");
            CardBadgeStyle.Apply(_assetLabel1, alignCenter: false);
            CardBadgeStyle.Apply(_assetLabel2, alignCenter: false);
            _phaseLabel = GetNodeOrNull<Label>("ActionPanel/PhaseLabel");
            _p1ScoreLabel = GetNodeOrNull<Label>("Player1Area/ScoreZone/ScoreLabel");
            _p2ScoreLabel = GetNodeOrNull<Label>("Player2Area/ScoreZone/ScoreLabel");
            CardBadgeStyle.Apply(_p1ScoreLabel);
            CardBadgeStyle.Apply(_p2ScoreLabel);
            _scoreContainer1 = GetNodeOrNull<Control>("Player1Area/ScoreZone/CardContainer");
            _scoreContainer2 = GetNodeOrNull<Control>("Player2Area/ScoreZone/CardContainer");
            _councilContainer1 = GetNodeOrNull<Control>("Player1Area/CouncilContainer");
            _councilContainer2 = GetNodeOrNull<Control>("Player2Area/CouncilContainer");
            _stackScroll = GetNodeOrNull<ScrollContainer>("StackPanel/StackScroll");
            _stackContainer = _stackScroll?.GetNodeOrNull<Control>("StackContainer");
            // 【2026-10-20·用户口径】堆叠区标题与卡面封/附角标统一风格（金色 + 黑描边）
            CardBadgeStyle.ApplyZoneHeaderLabel(GetNodeOrNull<Label>("StackPanel/StackHeader"));
            _resultLabel = GetNodeOrNull<Label>("CenterArea/ResultLabel");
            _concedeButton = GetNodeOrNull<Button>("ActionPanel/ConcedeButton");

            if (_areaCardUIScene == null)
                _areaCardUIScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/AreaCardUI.tscn");
            if (_areaSlotScene == null)
                _areaSlotScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/AreaSlot.tscn");
            if (_councilUIScene == null)
                _councilUIScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CouncilCardUI.tscn");
            if (_stackEntryScene == null)
                _stackEntryScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/StackEntryUI.tscn");
            if (_stackArrowScene == null)
                _stackArrowScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/StackArrow.tscn");

            _arrowLayer = GetNodeOrNull<Control>("ArrowLayer");
            if (_arrowLayer == null)
            {
                _arrowLayer = new Control
                {
                    Name = "ArrowLayer",
                    MouseFilter = MouseFilterEnum.Ignore,
                    ZIndex = Layers.Arrows,
                    ZAsRelative = false,
                };
                _arrowLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                AddChild(_arrowLayer);
            }
            if (_stackArrowScene != null)
            {
                _handTargetArrow = _stackArrowScene.Instantiate<StackArrow>();
                _handTargetArrow.Name = "HandTargetArrow";
                _handTargetArrow.Visible = false;
                _arrowLayer.AddChild(_handTargetArrow);
            }

#if GODOT_WEB
            if (StageLocalOpening) return;
#endif
            BuildPresentationTools();
            BuildArenaCommands();
        }

        internal void BuildPresentationTools()
        {
            // 【鼠标悬浮预览】联机侧同样接管：查看者＝本机座位（`_viewSeat`）。
            // 判定＝同一份 `CovertInspectRule` 单一真相源：自己的卡（含暗藏者）与公开卡可弹；
            // **对手手牌**在联机投影里本就是隐藏占位（`IsHidden`，无模板）→ 判定直接为假；
            // **对手暗藏者**需 JC057（未横置 + 同地区）授权 —— 但联机客户端**不持有隐藏卡的模板/卡图**
            // （服务端只下发占位），故即便授权成立也**没有卡面可显示**：该情形留作已知联机缺口（见清单 §7.9 K8）。
            _hoverPreview = new CardHoverPreview { Name = "CardHoverPreview", ZIndex = Layers.CardHoverPreview };
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using (new FrameAuditSpan("audit.hover"))
#endif
                AddChild(_hoverPreview);
            CardPreviewBus.Attach(card => Script.Manager.CovertInspectRule.CanViewerSeeCardFace(
                card, _viewSeat, _matchClient?.ClientCardManager), _hoverPreview, () => _viewSeat);
            // 【2026-11-15·用户报障「座位2 悬浮自己的暗藏者 → 服务端拒绝」】
            // 旧实现在 `_Ready` 里传的是**当时**的 `_viewSeat`（＝字段默认 1，真座位随后才由
            // `AttachSession`/`AttachLocalSeats → SwitchViewTo` 写入）⇒ 座位 2 的客户端把查看者永久记成 1，
            // 悬浮**自己的**暗藏者时被判成"别人的卡"并上行 `InspectByHover`，服务端按规则拒绝 ⇒ 弹窗。
            // 现在改成传取值委托（`() => _viewSeat`），换座位/晚绑定一律自动跟随。
            CardPreviewBus.AuthorizedHover = card =>
            {
                _inspectUplinkIntentId = _matchClient?.SendIntentAs(_viewSeat, PlayerIntent.Kind.InspectByHover, card.UID);
            };

            // 【2026-11-03·DQ011】"公开展示"提示条：`UiNotificationBus.CardRevealed` 是**进程内**事件，
            // 联机服务端没有战场 UI 订阅它 ⇒ 客户端只能从快照的 `RevealLog` 拿到展示事件。
            // 这里挂一条常驻浮层（`MouseFilter=Ignore`，不吃点击），由 `FlushRevealLog` 增量喂入。
            _revealToast = new PublicRevealToast { Name = "PublicRevealToast" };
            AddChild(_revealToast);
            _historyDrawer = new MatchHistoryDrawer { Name = "MatchHistory" };
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using (new FrameAuditSpan("audit.history"))
#endif
                AddChild(_historyDrawer);

            // 【P3b】角标悬浮展开（联机侧纯浏览：无 CardPickWindow，点成员只收起）
            InitBadgePeek();

            // 【行动权计时 · 2026-11-05】顶部倒计时条（服务端每秒喂数，见 `ClientSession.OnActionClock`）
            BuildActionClockBar();

            // 【2026-10-20 区域背景】各区域铺背景图（等比铺满裁切，绝不拉伸）。
            // 与单机 `Arena` 共用 `ArenaBackdrop`（两端节点路径一致），避免各写一份漂移。
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using (new FrameAuditSpan("audit.backdrop"))
#endif
                ArenaBackdrop.Apply(this);
        }

        internal void BuildArenaCommands()
        {

            // 【2026-11-04】让过按钮栏：把「让过」从窄面板(140px)搬到本方区底部，
            // 与「直到[阶段▾]让过」「智能让过」并排（见 `BuildPassActionBar`）。
            BuildPassActionBar();
            BuildTimelineControls();
            var endTurnBtn = GetNodeOrNull<Button>("ActionPanel/EndTurnButton");
            UITheme.ApplySecondaryButton(endTurnBtn, shellFeedback: true);
            if (endTurnBtn != null) endTurnBtn.Pressed += () => DoEndTurn(_viewSeat);

            // 基础行动：派遣暗藏 / 建立资产（联机→上行意图，服务端裁决）
            // 【2026-12-04·用户报障】两个按钮必须是**纯鼠标按钮**（不拿键盘焦点），理由见
            // `MakeMouseOnly`：否则点过一次之后焦点常驻，空格让过会被按钮当成 `ui_accept` 吞掉。
            _deployCovertBtn = GetNodeOrNull<Button>("Player1Area/DeployCovertButton");
            UITheme.ApplySecondaryButton(_deployCovertBtn, shellFeedback: true);
            MakeMouseOnly(_deployCovertBtn);
            if (_deployCovertBtn != null)
                _deployCovertBtn.Pressed += () => { _deployCovertBtn.ReleaseFocus(); ToggleMask(MaskMode.DeployCovert); };
            _establishAssetBtn = GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
            UITheme.ApplySecondaryButton(_establishAssetBtn, shellFeedback: true);
            MakeMouseOnly(_establishAssetBtn);
            if (_establishAssetBtn != null)
                _establishAssetBtn.Pressed += () => { _establishAssetBtn.ReleaseFocus(); ToggleMask(MaskMode.EstablishAsset); };
            foreach (var action in new[] { _deployCovertBtn, _establishAssetBtn })
            {
                if (action == null) continue;
                action.CustomMinimumSize = new Vector2(90, ActionButtonHeight);
                action.Size = action.CustomMinimumSize;
                action.Position = new Vector2(action == _establishAssetBtn ? 240 : 338, 234 + (58 - ActionButtonHeight) / 2);
            }
            MakeMouseOnly(endTurnBtn);
            MakeMouseOnly(_concedeButton);
            UITheme.ApplyDangerButton(_concedeButton, shellFeedback: true);
            if (_concedeButton != null) _concedeButton.Pressed += () => DoConcede(_viewSeat);

            // PM 调试命令输入框（联机客户端：上行 DebugCommand 意图，由服务端权威执行）
            _commandInput = GetNodeOrNull<TextEdit>("CommandInput");
            if (_commandInput != null)
            {
                _commandInput.Visible = false;
                _commandInput.ZIndex = CommandInputZIndex;   // 拉到最上层：否则秘社/卡牌会压在命令框上方
                _commandInput.GuiInput += OnCommandInputGuiInput;
            }

            // PM 面板（P0/P1）：默认收起，F3 展开；与上面的 `~` 文本框共用同一条命令通道
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using (new FrameAuditSpan("audit.pm"))
#endif
                CreatePmPad();

            // 【诊断开关·2026-12-05】⚠ **必须同时查 `GetCmdlineUserArgs()`**。
            // Godot 4 里 `OS.GetCmdlineArgs()` 只含**引擎自身**参数，`--` 之后的用户参数
            // 只能从 `OS.GetCmdlineUserArgs()` 取（`TestsRunner` 也是这么解析的）。
            // 原来四处都只查前者 ⇒ 经测试宿主跑 `--only=… --wp-animlog` 时开关**从未生效**，
            // 动画取证只能靠"改代码再跑"（2026-12-05 查结附动画红项时踩到）。
            static bool HasFlag(string flag)
                => System.Array.IndexOf(OS.GetCmdlineArgs(), flag) >= 0
                   || System.Array.IndexOf(OS.GetCmdlineUserArgs(), flag) >= 0;

            // 【2026-11-07·R1】`--wp-timing`：重建流水线四段耗时打点（只读时间，不改行为）。
            if (HasFlag("--wp-timing"))
            {
                TimingLogEnabled = true;
                GD.Print("[ArenaOl][R1] --wp-timing 已开启：每份快照打印重建四段耗时");
            }
            if (HasFlag("--wp-timing2"))
            {
                TimingLogEnabled = true;
                TimingVerboseEnabled = true;
                GD.Print("[ArenaOl][R1] --wp-timing2 已开启：打印各子步骤耗时");
            }

            // 【2026-11-06·A1】`--wp-animlog`：动画取证开关（见 `AnimLogEnabled`）。只影响日志，不改任何行为。
            if (HasFlag("--wp-animlog"))
            {
                AnimLogEnabled = true;
                VerbosePresentation = true;
                CardMoveAnim.Diagnose = true;
                GD.Print("[ArenaOl][动画] --wp-animlog 已开启：逐卡位移取证");
            }

            // 【临时诊断·待删】`--wp-autopass`：无头冒烟自动推进到游戏结束，
            // 用于观察 DrawPhase 抽牌是否真的补上了牌堆起点（`AddOriginPoses` 的日志）。
            if (HasFlag("--wp-autopass"))
            {
                var t = new Timer { WaitTime = 2.0, OneShot = false };
                bool mulliganAutoSent = false;
                t.Timeout += () =>
                {
                    var turn = _matchClient?.ClientTurnManager;
                    if (AnimLogEnabled)
                        GD.Print($"[ArenaOl][诊断] tick：阶段={(turn == null ? "null" : turn.CurrentPhase.ToString())}"
                            + $" 已上报={_mulliganReportedLocal} 手牌多选={_handPickActive}/{_handPickIsMulligan}"
                            + $" 调度窗={(_mulliganWindow != null && GodotObject.IsInstanceValid(_mulliganWindow))}"
                            + $" 让过目标={ViewAutoPass.Target}");
                    // ① 调度走了"场上手牌多选"：替玩家点"确认调度"（默认不换牌）
                    if (_handPickIsMulligan) { SubmitHandPick(); return; }
                    // ② 热座冒烟：服务端要等**双方**上报才结算，而无人值守时第二个座位永远没人点。
                    //    这里直接按协议替两个座位各报一次"不换牌"。只服务冒烟，不改任何生产逻辑。
                    if (turn != null && turn.IsMulliganPhase)
                    {
                        if (!mulliganAutoSent)
                        {
                            mulliganAutoSent = true;
                            SendIntentWithSeat(1, Script.Net.PlayerIntent.Kind.MulliganReport);
                            SendIntentWithSeat(2, Script.Net.PlayerIntent.Kind.MulliganReport);
                            GD.Print("[ArenaOl][诊断] --wp-autopass 代报双方调度（不换牌）");
                        }
                        return;
                    }
                    if (ViewAutoPass.Target < 0) ActivateAutoPass(AutoPassRule.GameEndTarget);
                };
                AddChild(t);
                t.Start();
                GD.Print("[ArenaOl][诊断] --wp-autopass 已启动（自动提交调度 + 自动让过）");
            }
        }

        /// <summary>
        /// 挂载"客户端对局视图"（统一入口，增量 B）：
        ///   · 单场装配器路径传 `NetworkMatchLauncher`；
        ///   · 大厅路径传 `ClientSession`（一条连接贯穿大厅与对局）。
        /// 两者都实现 <see cref="IMatchClientView"/>，故战场表现层只有一条代码路径。
        /// </summary>
        public void AttachMatchClient(IMatchClientView client, int localPlayerId = 1)
        {
            if (client == null)
            {
                DetachLauncher();
                return;
            }

            // ① 登记座位路由表 + 订阅"决策类"事件（**跨视角保持**：另一个座位的请求也要收得到，
            //    否则切到 P2 视角时 P1 的 ChoiceRequest 根本到不了本进程，对局会卡在等待上）。
            RegisterSeatClient(localPlayerId, client);

            // ② 切视角（快照订阅 + 补帧重建）
            SwitchViewTo(client, localPlayerId);
        }

        /// <summary>
        /// 只登记座位、**不切视角**（本地联机专用）：本地对局有两条真实连接，渲染永远只看一条
        /// （`OnClientSnapshot` 必须唯一），但**两条都要登记**，否则
        ///   · 空格让过 / 决策回包找不到另一座位那条会话 → 服务端判越权、等待永不完成；
        ///   · F1/F2 切过去时 `_seatClients` 里没有那个座位。
        /// </summary>
        public void RegisterSeatClient(int seat, IMatchClientView client)
        {
            if (client == null || (seat != 1 && seat != 2)) return;
            _seatClients[seat] = client;
            SubscribeSeatEvents(seat, client);
        }

        /// <summary>
        /// 【本地对局入口】把两条会话一次挂上：座位1 为初始视角，座位2 只登记。
        /// 调用方：`OnlineArenaEntry`（`LocalMatchLauncher.IsActive` 为真时走这里）。
        /// </summary>
        public void AttachLocalSeats(IMatchClientView seat1Client, IMatchClientView seat2Client, int viewSeat = 1)
        {
            if (seat1Client == null && seat2Client == null)
            {
                DetachLauncher();
                return;
            }
            if (seat1Client != null) RegisterSeatClient(1, seat1Client);
            if (seat2Client != null) RegisterSeatClient(2, seat2Client);

            // 单机测试模式（本地服务端 + 双会话）＝ 唯一允许 F1/F2 切视角的形态
            _viewSeatLocked = false;

            // 【行动权计时】本地对局：两条会话都会各自收到时钟（服务端按座位下发）；
            // 只订阅座位1那条即可 —— 报文内容相同，订阅两条会让同一条时钟被画两遍。
            if (seat1Client is Script.Net.Godot.ClientSession clockSession)
            {
                _clockSession = clockSession;
                _clockSession.OnActionClock -= OnActionClock;
                _clockSession.OnActionClock += OnActionClock;
            }

            int start = viewSeat == 2 && seat2Client != null ? 2 : 1;
            var startClient = start == 2 ? seat2Client : seat1Client;
            if (startClient != null) SwitchViewTo(startClient, start);
            // 开局检索可能在战场挂载前已发给另一席。两条会话都已订阅，可以安全重放。
            (start == 2 ? seat1Client : seat2Client)?.ReplayHeldChoiceRequest();
        }

        /// <summary>
        /// 订阅"决策类"事件（幂等）。**只订阅一次、不随视角切换解绑**：
        /// 服务端 `NetworkInputGateway.RequestChoice` 把请求**只发给目标座位那一条会话**，
        /// 若按视角解绑，切到另一视角后对手座位待决的请求就再也收不到（快照里 `PendingInput` 虽可见但无事件驱动）。
        /// </summary>
        private void SubscribeSeatEvents(int seat, IMatchClientView client)
        {
            if (client == null) return;
            UnsubscribeSeatEvents(client);
            client.OnClientChoiceRequest += OnClientChoiceRequest;
            // 回执来自发起动作的会话。观战或切换视角时，BOT 的回执仍只供 BOT 自己处理。
            if (IsBotSeat(seat)) return;
            client.OnClientChoiceAck += OnClientChoiceAck;
            client.OnClientIntentRejected += OnClientIntentRejected;
        }

        private void UnsubscribeSeatEvents(IMatchClientView client)
        {
            if (client == null) return;
            client.OnClientChoiceRequest -= OnClientChoiceRequest;
            client.OnClientChoiceAck -= OnClientChoiceAck;
            client.OnClientIntentRejected -= OnClientIntentRejected;
        }

        /// <summary>摘掉当前视角的快照订阅（`OnClientSnapshot` 是"唯一渲染源"，必须随视角唯一）。</summary>
        private void DetachSnapshotSubscription()
        {
            if (_matchClient == null) return;
            _matchClient.OnClientSnapshot -= OnSnapshotReceived;
        }

        /// <summary>
        /// 把"渲染视角"切到某条会话（F1/F2 的唯一落点）。不做状态复位——复位由
        /// <see cref="SwitchViewSeat"/> 负责，本方法只管订阅与补帧，便于 `AttachMatchClient` 复用。
        /// </summary>
        private void SwitchViewTo(IMatchClientView client, int seat)
        {
            CancelPassPrompt();
            DetachSnapshotSubscription();
            _matchClient = client;
            _viewSeat = seat;
            ResetProjection(seat);
            SubscribeView(client, seat);
        }

        private void ResetProjection(int seat)
        {
            _historyDrawer?.AwaitView();
            _revealToast?.Clear();
            _revealBaselineInitialized = false;
            _lastRevealSeq = 0;
            _publicToastBaseline = 0;
            _hasPublicToastBaseline = false;
            _actingSeat = seat;
            _pendingChoiceSeat = 0;
            _inspectUplinkIntentId = null;   // 【2026-11-15】换视角/换局：作废上一局那条悬浮检视回执的比对
            _preparedFrame = default;
            _snapshotQueue.Reset();   // 换局/换视角：清空基准快照与待应用队列
            _covertShuffles.Clear();
            ClearMovementPlayback();
            _snapshotCooldownFrames = 0;   // 冷却也必须清：否则新视角首帧会被上一局残留的冷却拖住
            // 【2026-11-06·A3】账本必须一起清：换视角/重连首帧若还拿着"上一局的屏幕坐标"当起点，
            // 会从画面任意位置飞一堆卡过来（首帧本就不该有迁移）。
            _ledger.Clear();
            // 【P5】预测卡也必须一起清：换视角/换局后旧视角的 GhostCard 会孤零零留在飞行层，
            // 且它隐藏的那张手牌在新视角下可能是对手的牌 —— 不复位就是"凭空少一张 + 凭空多一张"。
            ClearLocalPresentations();
            foreach (var ghost in _publicMoveGhosts) ghost.QueueFree();
            _publicMoveGhosts.Clear();
            _pmPad?.SetDefaultPlayer(seat);   // PM 面板的"玩家"默认值跟随视角座位
            // 【7-1】视角一变，`HandCtr` / `AssetCtr` / `GraveZoneOf` 的映射整体换半边
            // ⇒ 按新视角的容器去清，旧视角容器里的节点会残留成"两张一样的卡"。下一次重建必须整桌清空。
            InvalidatePartHistory();
        }

        private void SubscribeView(IMatchClientView client, int seat)
        {
            client.OnClientSnapshot += OnSnapshotReceived;
            if (client.LastSnapshot != null)
            {
                GD.Print($"[ArenaOl] 补帧：使用最近一次快照重建战场（视角 P{seat}，晚挂载/切视角场景）");
                OnSnapshotReceived(client.LastSnapshot);
            }
            else RefreshPassDestination(null);
            // 先补帧再放行重连时扣留的选择。
            client.ReplayHeldChoiceRequest();
        }

        /// <summary>兼容旧调用点（单场装配器）。</summary>
        public void AttachLauncher(NetworkMatchLauncher launcher, int localPlayerId = 1)
            => AttachMatchClient(launcher, localPlayerId);

        /// <summary>兼容旧调用点（大厅会话）。</summary>
        public void AttachSession(Script.Net.Godot.ClientSession session, int localPlayerId = 0)
        {
            // 【加入 BOT】联机（含房里有电脑）固定本方视角：F1/F2 不生效
            _viewSeatLocked = true;
            AttachMatchClient(session, localPlayerId != 0 ? localPlayerId : session.MySeat);
            // 【行动权计时 · 2026-11-05】订阅服务端每秒下发的时钟（大厅会话才有；纯接口路径没有该事件）
            if (session != null)
            {
                _clockSession = session;
                session.OnActionClock += OnActionClock;
                if (_lastClock != null) ApplyActionClock(_lastClock);   // 迟订阅补一帧
            }
        }

        /// <summary>【对局结束 → 战场页展示获胜者】由服务端房间广播的权威结果驱动（对齐单机居中结算文字）。</summary>
        /// <param name="winnerSeat">获胜座位（1/2）；0 表示无胜者（服务端中止）。</param>
        public void ShowMatchResult(int winnerSeat)
        {
            _matchResultShown = true;
            _lastClock = null;
            if (_actionClockBar != null && GodotObject.IsInstanceValid(_actionClockBar)) _actionClockBar.Visible = false;
            if (_resultLabel == null) return;
            _resultLabel.Text = winnerSeat <= 0 ? "平局"
                : PlayerSide.Name(winnerSeat) + "获胜！";
            _resultLabel.Visible = true;
            GD.Print($"[ArenaOl] 展示对局结果：{_resultLabel.Text}（获胜座位 {winnerSeat}）");
        }

        // ==================== 行动权倒计时（2026-11-05） ====================

        /// <summary>
        /// 在战场顶部居中建一条"谁在行动 · 还剩多久"的进度条。
        ///
        /// 为什么必须有可见倒计时：3 分钟超时对**所有玩家**生效（不只掉线者）。
        /// 没有可见计时的话，玩家会在毫无预警的情况下被判负 —— 这是体验事故，不是"少个装饰"。
        ///
        /// 数据每秒由服务端下发（`ActionClockSnap`）。**刻意不做本地倒计时推算**：
        /// 客户端本地推算会与服务端的判负时刻漂移（网络延迟 + 暂停），
        /// 玩家会看到"数字还有 20 秒却已经被判负"。宁可每秒多收一条小包。
        /// </summary>
        private void BuildActionClockBar()
        {
            if (_actionClockBar != null && GodotObject.IsInstanceValid(_actionClockBar)) return;
            if (!IsInsideTree()) return;   // 未进树时 AddChild 的锚点计算不可靠，等下一帧再建

            _actionClockBar = new Control
            {
                Name = "ActionClockBar",
                MouseFilter = MouseFilterEnum.Ignore,
                ZIndex = Layers.ActionClockHud,
                ZAsRelative = false,
                Visible = false,
            };
            _actionClockBar.SetAnchorsPreset(LayoutPreset.TopWide);
            _actionClockBar.OffsetLeft = 0;
            _actionClockBar.OffsetRight = 0;
            _actionClockBar.OffsetTop = 4;
            _actionClockBar.OffsetBottom = 4;
            AddChild(_actionClockBar);

            var panel = new PanelContainer
            {
                MouseFilter = MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(240, 0),
            };
            panel.SetAnchorsPreset(LayoutPreset.CenterTop);
            panel.OffsetLeft = -120;
            panel.OffsetRight = 120;
            panel.OffsetTop = 0;
            panel.OffsetBottom = 0;
            UITheme.ApplyPanel(panel);
            _actionClockBar.AddChild(panel);

            var box = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            box.AddThemeConstantOverride("separation", 3);
            panel.AddChild(box);

            _actionClockLabel = new Label
            {
                Text = "",
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            UITheme.ApplyBody(_actionClockLabel);
            box.AddChild(_actionClockLabel);

            _actionClockProgress = new ProgressBar
            {
                MinValue = 0,
                MaxValue = 1,
                Value = 1,
                ShowPercentage = false,
                CustomMinimumSize = new Vector2(220, 8),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            _actionClockFillNormal = MakeClockFill(UITheme.Gold);
            _actionClockFillWarn = MakeClockFill(new Color(0.86f, 0.29f, 0.26f));   // 告警红（最后 60 秒）
            _actionClockProgress.AddThemeStyleboxOverride("fill", _actionClockFillNormal);
            box.AddChild(_actionClockProgress);
        }

        private static StyleBoxFlat MakeClockFill(Color color)
        {
            var sb = new StyleBoxFlat { BgColor = color };
            sb.SetCornerRadiusAll(3);
            return sb;
        }

        private void OnActionClock(Script.Net.ActionClockSnap snap)
        {
            _lastClock = snap;
            ApplyActionClock(snap);
        }

        /// <summary>
        /// 【行动权计时 · 2026-11-05】每 2 秒上行一条 `Kind.ClockSync`，续订服务端的时钟下发。
        ///
        /// 为什么把时钟做成"订阅制"而不是无条件广播：服务端每秒下发两条 `action_clock` 信封，
        /// 实测会干扰同进程内**没有 UI 的驱动方**（`SmartBotMatchTests` 的机器人因此不再出牌，
        /// 全量回归直接红）。而时钟的唯一消费者就是本页这条进度条。改成订阅制后：
        ///   · 战场页在 ⇒ 有进度条；离开/掉线 ⇒ 6 秒（服务端 TTL）自动停发，不会漏流；
        ///   · 机器人、无界面客户端一条都收不到，零干扰、零额外带宽。
        /// 订阅**不算行动**（服务端在 `MarkAction` 之前拦掉），所以刷订阅逃避不了 3 分钟判负。
        /// </summary>
        private void TickClockSubscription(double delta)
        {
            if (_matchResultShown || _matchClient == null) return;
            _clockSubAccum += delta;
            if (_clockSubAccum < ClockSubIntervalSeconds) return;
            _clockSubAccum = 0;
            _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.ClockSync);
        }

        /// <summary>
        /// 把一条时钟快照画到进度条上。
        /// 显示对象的选择：优先显示当前计时席；双方同时等待决策或调度时，显示本视角座位。
        /// 若选中的座位当前没在计时，自动退到另一方（调度阶段常出现"我先上报了、对手还在想"）。
        /// </summary>
        private void ApplyActionClock(Script.Net.ActionClockSnap snap)
        {
            if (snap == null) return;
            BuildActionClockBar();
            if (_actionClockBar == null || !GodotObject.IsInstanceValid(_actionClockBar)) return;

            int showSeat = snap.PrioritySeat == 1 || snap.PrioritySeat == 2 ? snap.PrioritySeat : _viewSeat;
            int remain = showSeat == 1 ? snap.Seat1RemainingMs : snap.Seat2RemainingMs;

            if (remain < 0)
            {
                int other = showSeat == 1 ? 2 : 1;
                int otherRemain = other == 1 ? snap.Seat1RemainingMs : snap.Seat2RemainingMs;
                if (otherRemain < 0)
                {
                    // 没有任何人在计时（阶段过渡/结算中）：藏起来，避免一条空条挂在屏幕上
                    _actionClockBar.Visible = false;
                    return;
                }
                showSeat = other;
                remain = otherRemain;
            }

            int total = snap.TotalMs > 0 ? snap.TotalMs : 1;
            float ratio = Mathf.Clamp((float)remain / total, 0f, 1f);
            if (_actionClockProgress != null)
            {
                _actionClockProgress.Value = ratio;
                _actionClockProgress.AddThemeStyleboxOverride("fill",
                    remain <= 60000 ? _actionClockFillWarn : _actionClockFillNormal);
            }

            bool mulligan = _snapshotQueue.Applied?.CurrentPhase == (int)global::TurnManager.TurnPhase.Mulligan;
            string who = snap.PrioritySeat == 0
                ? (mulligan ? "开局调度" : "等待选择")
                : (showSeat == _viewSeat ? "你的行动" : "对手行动");
            if (_actionClockLabel != null)
                _actionClockLabel.Text = $"{who}　剩余 {FormatMmSs(remain / 1000)}";

            _actionClockBar.Visible = true;
        }

        /// <summary>
        /// 秒 → `mm:ss`。
        /// 【Web 安全】刻意写成手拼字符串：`$"{secs/60:00}"` 这类**数字格式串**会走 NumberFormatInfo，
        /// 在 Web 运行时上是既知 abort 路径（见 `Script/IO/WebSafeText.cs` 类头）。
        /// </summary>
        private static string FormatMmSs(int totalSeconds)
        {
            if (totalSeconds < 0) totalSeconds = 0;
            int mins = totalSeconds / 60;
            int secs = totalSeconds % 60;
            return (mins < 10 ? "0" : "") + Script.IO.WebSafeText.Int(mins)
                 + ":" + (secs < 10 ? "0" : "") + Script.IO.WebSafeText.Int(secs);
        }

        public void DetachLauncher()
        {
            CancelPassPrompt();
            foreach (var pool in _handPools) pool.Clear();
            foreach (var pool in _gravePools) pool.Clear();
            if (_matchClient != null) _matchClient.OnClientSnapshot -= OnSnapshotReceived;
            // 【行动权计时】会话是进程级长寿命对象：不退订会把时钟继续打在已释放的节点上
            if (_clockSession != null) _clockSession.OnActionClock -= OnActionClock;
            _clockSession = null;
            _lastClock = null;
            _clockSubAccum = 0;   // 离开战场：停止续订（服务端 6 秒 TTL 到期自动停发）
            if (_actionClockBar != null && GodotObject.IsInstanceValid(_actionClockBar)) _actionClockBar.Visible = false;
            // 【座位三件套】决策事件是"按座位"订阅的（跨视角保持），必须逐条退订；
            // 否则进程级长寿命的 `ClientSession` 会把后续决策请求继续打向已释放的本节点。
            foreach (var c in _seatClients.Values) UnsubscribeSeatEvents(c);
            _matchClient = null;
            _seenTimeline = null;
            RefreshPassDestination(null);
            _seatClients.Clear();
            // 座位会话摘掉后，按座位的让过状态也就没有意义了（否则会贴到下一局/下一场）
            CancelAllAutoPass();
            // 【2026-11-07】蒙版同理：它也是按座位存的本地状态，离开战场必须两格一起清，
            // 否则"上一局留着建立资产蒙版"会带到下一局的同一座位。
            _maskBySeat[0] = MaskMode.None;
            _maskBySeat[1] = MaskMode.None;
            _pendingChoiceSeat = 0;
            // 【2026-11-08·6-1】拆装战场：按请求登记的座位与未回包计数一并清（会话已摘，
            // 留着只会让"待答座位"永远非 0 ⇒ 菜单一直被禁、切视角一直被安全阀拦住）。
            // 🔴 只在拆装/离开战场清，`SwitchViewTo`（切视角）**不得**清：座位是请求的属性，不随视角变。
            ForgetOpeningPick();
            _choiceSeatByRequestId.Clear();
            _unansweredChoiceBySeat.Clear();
            _actingSeat = _viewSeat;
            // 【2026-10-17】丢弃尚未应用的快照：拆除后会话可能马上释放投影 Manager，
            // 残留队列若在下一帧被 Pump 就会应用到已释放的 Manager 上。
            _preparedFrame = default;
            _snapshotQueue.Reset();
            _choicesAwaitingPresentation.Clear();
            _covertShuffles.Clear();
            ClearMovementPlayback();
            // 【7-1】离开战场：分区历史必须作废（下一局是从零装配，容器里可能残留上一局的节点）。
            _revealBaselineInitialized = false;
            _lastRevealSeq = 0;
            InvalidatePartHistory();
        }

        // ==================== 键盘：空格让过 / F1·F2 切视角（本地联机） ====================
        // 口径（2026-10-27 用户定）：
        //   · 空格 = **当前行动权玩家**让过，与当前视角无关（行动权取服务端快照 PriorityPlayerId）；
        //   · F1/F2 = 切"看谁"；切完后的出牌/拖拽/激活一律以新视角座位身份上行。
        // 放 `_UnhandledKeyInput` 而非 `_Input`：先让按钮/列表/文本框消费，避免与卡面交互抢键。

        public override void _UnhandledKeyInput(InputEvent @event)
        {
            if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

            // 正在文本框输入（PM 调试命令 / 数值输入窗）时不拦截：这里按下的空格必须是空格
            var focus = GetViewport()?.GuiGetFocusOwner();
            if (focus is LineEdit || focus is TextEdit) return;

            switch (key.Keycode)
            {
                case Key.Space: PassAsPriority(); break;
                case Key.F1: SwitchViewSeat(1); break;
                case Key.F2: SwitchViewSeat(2); break;
                case Key.F3: TogglePmPad(); break;   // PM 面板（点选式命令面板）
            }
        }

        /// <summary>
        /// 切换渲染视角（F1/F2）。**只换"看谁"，不换对局**：两个座位共用同一服务端、同一房间。
        /// 切换前后各复位一次一次性状态——否则会出现"切到 P2 却不弹 P2 的调度窗""点了没反应"（见 §五 R2/R3）。
        /// </summary>
        public bool SwitchViewSeat(int seat)
        {
            if (seat != 1 && seat != 2) return false;
            // 【加入 BOT】联机对局：固定本方视角。按键仍会进来（F1/F2 是全局热键），
            // 这里给一条准确日志，避免玩家以为"按坏了"。
            if (_viewSeatLocked)
            {
                GD.Print("[ArenaOl] 联机对局固定为本方视角，不能切换视角（F1/F2 仅在单机测试模式可用）");
                return false;
            }
            if (seat == _viewSeat) return true;
            if (!_seatClients.TryGetValue(seat, out var client) || client == null)
            {
                GD.Print($"[ArenaOl] 视角切换忽略：没有座位 {seat} 的会话（纯联机只有一条连接）");
                return false;
            }

            if (GodotObject.IsInstanceValid(_openingPickWindow))
                _openingPickDraft = _openingPickWindow.CopySelectedCardUids();
            CloseOpeningPickWindow();
            ResetViewStateForSeatSwitch();    // ① 先清旧视角残留的窗口与标志
            SwitchViewTo(client, seat);       // ② 换快照订阅 + 用 LastSnapshot 补帧全量重建
            ResetViewStateForSeatSwitch();    // ③ 再清一次：补帧重建过程可能又挂上新状态
            if (_openingPickRequest?.PlayerId == seat) QueueChoiceForPresentation(_openingPickRequest);

            GD.Print($"[ArenaOl] 视角切换 → P{seat}（空格仍按行动权玩家让过）");
            return true;
        }

        /// <summary>
        /// 视角切换时的瞬态复位清单。**只碰"视觉/交互瞬态"，绝不动对局数据**：
        /// 对局状态由服务端快照权威重建，本地清写只会造成预测漂移。
        /// 注意 `_matchResultShown` **不复位**：结算文字在切视角后仍应保留。
        /// </summary>
        private void ResetViewStateForSeatSwitch()
        {
            ClearFieldTimeMarkers();
            _counterMotion?.Reset();
            _activationSelectionBusy = false;
            _noticeWindowOpen = false;
            _handPickActive = false;
            _mulliganReportedLocal = false;
            // 【2026-11-07·用户口径】先**校正**这一份蒙版：它在后台可能早就失效了
            // （期间行动权转交 / 阶段推进 / 次数用掉），切过来若还亮着就是"假激活态"。
            // 必须在 `SyncMaskGuides()` 之前清，否则会先弹窗再关掉（闪一下）。
            if (_maskMode != MaskMode.None && !CanDoBasicActionNow(_maskMode, out string maskWhy))
            {
                GD.Print($"[ArenaOl] 蒙版退出 P{_viewSeat}:{_maskMode} ← 切视角校正（{maskWhy}）");
                _maskMode = MaskMode.None;
            }
            // 【2026-11-07·用户口径】蒙版（建立资产 / 秘密派遣）**不再随切视角作废**：它与自动/智能让过一样
            // 是"按座位"的本地状态（见 `_maskBySeat`），切视角只换显示。这里只做两件事：
            //   ① 释放旧视角的提示窗实例（Window 不能跨视角复用同一个，直接释放最干净）；
            //   ② 按**新视角那一份**状态重建 —— 新座位没有蒙版就保持关闭，有则重建提示窗 + 落点描边。
            // 落点描边本身不必在这里强刷：切视角会 `ClearAllUI` → `RebuildAreas` 重建全部槽位，
            // 那里按当前视角的蒙版状态**逐个补描边**（见 `RebuildAreas`）。
            // 释放前先 `HideNotice`：`QueueFree` 要到帧末才生效，不隐藏的话旧提示窗会残留一帧。
            if (_maskHintWindow != null && GodotObject.IsInstanceValid(_maskHintWindow))
                _maskHintWindow.HideNotice();
            FreeNode(ref _maskHintWindow);
            SyncMaskGuides();
            UpdateOnlineActionButtons();   // 两个按钮的高亮跟随新座位那一份蒙版
            ApplyOnlineMaskDragGate();     // 新手牌容器的"可拖起资格 + 绿/紫蒙版"（重建时已刷，此处兜底）
            // 【2026-11-07】自动/智能让过**不再随切视角作废**：它是"按座位"的本地设置（见 `AutoPassSeatState`），
            // 切视角只换显示 —— 只刷按钮栏，让它跟随新座位那一份状态（高亮 / 下拉选中项 / 锁态）。
            RefreshAutoPassButtons();
            // 【PmPad·P1】拾取态必须作废：切完视角 `_cardUIMap` 整套重建，原来的描边引用与
            // "这一槽要填的是哪张卡"都不再有意义（填进去的 UID 可能属于对手视角的隐藏卡）。
            DisarmPmPick();

            FreeNode(ref _choicePromptPanel);
            FreeNode(ref _onlineChoiceWindow);
            FreeNode(ref _onlineTargetWindow);
            FreeNode(ref _onlinePayOrTapWindow);
            FreeNode(ref _onlineTriggerOrderWindow);
            FreeNode(ref _noticeWindow);
            FreeNode(ref _mulliganWindow);
            FreeNode(ref _onlineStrengthWindow);
            FreeNode(ref _onlineInvestigationWindow);
            if (_deckBottomOrderWindows.Count > 0)
            {
                foreach (var kv in _deckBottomOrderWindows)
                    if (kv.Value != null && GodotObject.IsInstanceValid(kv.Value)) kv.Value.QueueFree();
                _deckBottomOrderWindows.Clear();
            }
            FreeNode(ref _onlineInspectWindow);
            FreeNode(ref _onlinePickWindow);
            // 🔴 【2026-11-12 用户实测·切视角后全桌卡挤左上角】`_pilePeekHost` 是**外部容器**：
            // 资产区 `AssetContainer` 或墓地区 `GraveyardZone`（见 `TryAssetPile` / `TryGravePile`），
            // 属场景固定节点，不是本类自建的浮层 ⇒ **绝不能 `QueueFree`**。
            // 原写法 `FreeNode(ref _pilePeekHost)` 会在切视角（F1/F2）时把墓地区连同容器一起释放，
            // 随后补帧那份 `ApplySnapshot(forceAll:true)` 一进 `RebuildGraveyardPart → UnmapCardsIn(_p1GraveZone)`
            // 就抛 `ObjectDisposedException: 'GraveyardZone'` ⇒ 本帧重建在墓地这一步中断，
            // 末尾的 `ArrangeAll` / `SyncSmoothTargets` 全没跑 ⇒ 新节点留在默认位，**全桌卡挤在界面左上角**；
            // 下一份快照（让过）只重放脏分区、能走完排版 ⇒ 位置恢复，但墓地容器已永久消失，
            // 于是"每按一次 F1/F2 就再错一次"。与 `CollapseHoverPeeks()` 同口径：只清引用，宿主归场景所有。
            _pilePeekHost = null;
            _pilePeekInside = false;
            _peekRebuild = null;

            DetachBadgePeek();   // 角标浮层是自建 Control（不挂在窗口字段上），走它自己的收尾
            // 【2026-10-29 修复·切视角后悬停失效】`DetachBadgePeek` 会摘掉 `CardBadges.OnBadgeHover`，
            // 而本方法在 F1/F2 切视角时会被调用（前后各一次）⇒ 必须**成对重新武装**，
            // 否则"玩家按过一次 F1/F2 之后，封印区/附属区胶囊永远不展开"（单机本地对局必然要切视角操作双方，
            // 所以这个失效一进对局就会发生，用户实测反馈的正是它）。
            InitBadgePeek();
        }

        /// <summary>释放并清空一个 UI 引用（切视角/拆场时统一出口，避免 `parent=null` 式悬挂）。</summary>
        private static void FreeNode<T>(ref T node) where T : Node
        {
            if (node != null && GodotObject.IsInstanceValid(node)) node.QueueFree();
            node = null;
        }

        /// <summary>
        /// 离开战场页（切回房间页/大厅页）时**必须反订阅**：`ClientSession` 是进程级长寿命对象，
        /// 而本节点会被切场景释放；不反订阅会让后续快照/决策请求打到已释放节点（ObjectDisposedException）。
        /// </summary>
        public override void _ExitTree()
        {
            _counterMotion?.Reset();
            WebDiagnostics.Mark("arena.exit");
            ReleasePhaseInput();
            CardPreviewBus.Detach(_hoverPreview);   // 【鼠标悬浮预览】反注册（避免悬挂引用）
            DetachBadgePeek();
            CardBadges.ReleaseTree(this);
            DetachLauncher();
            // 【2026-10-20】静态开关复位（详见 CardTextVisibility.ResetSilent 的注释：此处不能派发事件）
            CardTextVisibility.ResetSilent();
            base._ExitTree();
        }

        /// <summary>
        /// 【P3b】角标悬浮展开（联机侧）。
        /// 【2026-10-18 用户口径】① 封印卡与附属卡来自不同区域 ⇒ 按 `CardBadgeKind` **分开列**，不混排；
        /// ② 双击面板里的卡＝发动激活能力（转调 `OnAttachmentDoubleClicked`，与场上双击同一出口，
        /// 客户端只上行意图，服务端权威校验）。
        /// 联机没有 `CardPickWindow`，"置选中"不适用 ⇒ 单击为纯浏览。
        /// </summary>
        private CardBadgePeek _badgePeek;
        /// <summary>鼠标连续离开"角标 + 面板"的时长（秒）；超过阈值才收起。</summary>
        private double _badgePeekMiss;

        // ---- 【2026-10-19】资产区（折叠成一摞）/ 墓地区：悬停弹卡列表 ----
        private Control _pilePeekHost;
        private bool _pilePeekInside;

        /// <summary>
        /// 【2026-10-30】"用同一份参数重建当前悬停面板"的委托（资产/墓地列表、封印/附属角标面板都登记）。
        /// 用途：**横置取费**上行后服务端会推快照并全量重建卡 UI，而悬停面板里的镜像卡不会自己更新
        /// （会停在"未横置"），必须原地重建一次——否则玩家点完看不出任何变化，以为没生效。
        /// </summary>
        private System.Action _peekRebuild;

        /// <summary>本实例挂上去的"离开角标"回调。摘钩子时按引用比对——不能无条件置 null，
        /// 否则旧战场 `_ExitTree` 晚于新战场 `_Ready` 执行时会把新战场刚挂上的钩子也摘掉
        /// （表现为"重开一局后角标悬停又失效"）。</summary>
        private System.Action<Control, CardBadgeKind> _badgeHoverEndHandler;

        /// <summary>装配角标悬停钩子。**幂等且可重复调用**：F1/F2 切视角会 `Detach` 后立刻 `Init` 重新武装。</summary>
        private void InitBadgePeek()
        {
            CardBadges.OnBadgeHover = ShowBadgePeek;
            // 展开与收起都是**每帧几何轮询**（见 `TickBadgeHover` / `TickBadgePeek` 注释）：
            // 胶囊是排版产物，事件驱动的 `mouse_entered` 在"鼠标不动、角标凭空出现"时不会补发，
            // 只靠事件会出现"角标在、悬停完全没反应"（用户实测反馈）。收起同理（面板→空白处没有事件）。
            _badgeHoverEndHandler ??= (host, kind) => _badgePeekMiss = 0.0;
            CardBadges.OnBadgeHoverEnd = _badgeHoverEndHandler;
        }

        private void DetachBadgePeek()
        {
            if (CardBadges.OnBadgeHover == (System.Action<Control, CardBadgeKind>)ShowBadgePeek)
                CardBadges.OnBadgeHover = null;
            if (_badgeHoverEndHandler != null && ReferenceEquals(CardBadges.OnBadgeHoverEnd, _badgeHoverEndHandler))
                CardBadges.OnBadgeHoverEnd = null;
            // 【2026-10-29 修复·切视角后悬停失效】这里**只清 hover 记账**，不能连胶囊登记表一起清：
            // 登记表是进程级静态的，而切视角（F1/F2）会走 `ResetViewStateForSeatSwitch` 调用本方法；
            // 旧写法把登记表一并清空，随后重建出的胶囊只在"首次建出"时登记过一次，
            // ⇒ 玩家视角切一次之后，封印区/附属区胶囊还画在卡上，却永远命中不到（用户实测"依然没有展开"）。
            CardBadges.ForgetHover();
            if (_badgePeek != null && GodotObject.IsInstanceValid(_badgePeek)) _badgePeek.HideNow();
        }

        private void ShowBadgePeek(Control host, CardBadgeKind kind)
            => ShowBadgePeekAt(host, kind, GetGlobalMousePosition());

        private void ShowBadgePeekAt(Control host, CardBadgeKind kind, Vector2 pointerPosition)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return;
            if (_areasContent?.IsAncestorOf(host) == true && !AreaViewportContains(pointerPosition)) return;
            var inst = host is CardUI c ? c.Instance : (host as CouncilCardUI)?.Instance;
            if (inst == null) return;

            var members = new System.Collections.Generic.List<CardInstance>();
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
            if (members.Count == 0) return;

            WebDiagnostics.Mark("badge.open", $"host={inst.UID} council={host is CouncilCardUI} kind={kind} count={members.Count}");
            _badgePeekMiss = 0.0;
            OpenExclusivePeek();   // 关掉战场单卡浮层 + 声明独占（面板收起时由 HideNow 释放）

            // 【2026-11-11】收口到 EnsureBadgePeek：取/建面板 + 钉树序。
            // 必须**无条件**调用（已存在时也要重钉一次），否则旧的 `if (null)` 守卫会把"修树序"这一步整个跳过。
            EnsureBadgePeek();
            // 标题写明"双击做什么"（折叠后看不到卡面、也没有其它提示，只能靠猜；封印卡通常无可发动能力，不加这句）
            // 【2026-10-30】附属卡面板有两种双击语义：**横置取费**（JC115 这类"横置：你获得N"的附属）与
            // **发动能力**（JC020 等横置产出其它效果的附属）⇒ 标题按面板成员的实际语义给，别让玩家猜错。
            string title;
            if (kind == CardBadgeKind.Seal)
                title = members.Any(m => ClientLegalityView?.SealedPlayUids?.Contains(m.UID) == true)
                    ? "封印卡（双击可打出的牌）" : "封印卡";
            else
            {
                // 【2026-10-30】只有"全部成员都是横置产费卡 **且都还没横置**"时才提示取费：
                // 全横置时双击只会打开能力面板（那条『横置本角色』置灰），标题再写"横置取费"就是骗人。
                bool allTapForMana = members.Count > 0;
                foreach (var m in members)
                {
                    if (m == null || m.IsTapped || ActivateEligibility.GetTapTemporaryManaAmount(m) <= 0)
                    {
                        allTapForMana = false;
                        break;
                    }
                }
                // 【WM010·2026-11-30】有「可推进」计划时标题改口：计划卡没有激活能力，
                // 仍写"双击发动能力"会让玩家以为点不动（这正是一条上报缺陷的表现）。
                bool anyAdvanceable = members.Any(m => m != null
                    && ClientLegalityView?.AdvancePlanUids?.Contains(m.UID) == true);
                title = allTapForMana
                    ? "附属卡（双击横置取费）"
                    : anyAdvanceable ? "附属卡（双击推进计划）" : "附属卡（双击发动能力）";
            }
            // 【2026-10-19 修复·JC020】单击出口**绝不能是"收起面板"**：双击的第一次按下就是一次单击，
            // 旧写法（把 onPick 接到 HideNow）会在第一次按下时就把面板关掉 ⇒ 第二次按下（`DoubleClick`）
            // 落在空白处，激活永远发不动（用户实测原话："点击附属卡展示窗口，窗口直接变关"）。
            // 现与资产/墓地列表同口径：有联机选卡窗就只置选中，没有就纯浏览（面板保持打开）。
            _badgePeek.ShowNear(host, title, members, OnPileMemberPicked, OnBadgeMemberActivated);
            // 【2026-10-30】同上：记住重建方式（成员集合/横置态可能随快照变化，如 JC115 横置后）
            var rebuiltHost = host;
            var rebuiltKind = kind;
            _peekRebuild = () =>
            {
                if (rebuiltHost == null || !GodotObject.IsInstanceValid(rebuiltHost)) return;
                ShowBadgePeek(rebuiltHost, rebuiltKind);
            };
        }

        /// <summary>展开面板里双击成员 ⇒ 走既有联机双击链路（上行激活意图，服务端校验）。</summary>
        private void OnBadgeMemberActivated(CardUI ui)
        {
            if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) return;

            var card = ui.Instance;
            if (card.CurrentZone == CardZone.SealedZone
                && _viewSeat == _actingSeat
                && ClientLegalityView?.SealedPlayUids?.Contains(card.UID) == true)
            {
                HealStaleLocalModalFlag();
                if (_activationSelectionBusy || _activationTargetActive || _noticeWindowOpen) return;
                _badgePeek?.HideNow();
                if ((card.EffectiveCategoryFlag & CardCategory.Character) != 0)
                    BeginOnlinePlayAreaSelection(card);
                else
                    BeginOnlinePlayCardTargetSelection(card);
                return;
            }

            // 【2026-10-30 用户口径】JC115 备用资金与"双击资产区卡"**完全同一套逻辑**：
            // 双击＝横置取费（1 点临时费用，不入堆叠、不可被响应），且面板**保持打开**。
            if (TryTapForTemporaryManaByDoubleClick(ui, "附属面板")) return;

            // 【WM010·2026-11-30】「可推进」计划：双击＝付费推进（面板保持打开，便于连续推进）。
            if (TryAdvancePlanByDoubleClick(ui, "附属面板")) return;

            _badgePeek?.HideNow();
            GD.Print($"[ArenaOl] 角标展开面板双击激活：{ui.Instance.PlayerTemplate?.CardName}（{ui.Instance.UID}）");
            OnAttachmentDoubleClicked(ui);
        }

        /// <summary>
        /// 收起判定：每帧矩形轮询（与单机 `Arena.TickBadgePeek` 同口径）。
        ///
        /// 不能只靠 `mouse_exited`：鼠标常规路径是「角标 → 面板 → 空白处」，角标 exit 发生在第一步，
        /// 从面板移出时没有任何节点会收到通知 ⇒ 面板永久挂着。轮询同时保证"面板 vs 整卡预览"互斥。
        /// </summary>
        /// <summary>
        /// 【2026-10-21】展开面板前：关掉战场单卡浮层 + 声明**独占**（与单机 `Arena.OpenExclusivePeek` 同口径）。
        /// 独占期间战场单卡悬浮请求被丢弃；释放由 `CardBadgePeek.HideNow` 统一做。
        /// </summary>
        private void OpenExclusivePeek()
        {
            CardPreviewBus.HideAll();
            CardPreviewBus.ClaimExclusive(CardBadgePeek.ExclusiveTag);
        }

        /// <summary>
        /// 【2026-11-11·用户实测·P2 视角】落点是否被 **PM 面板的可见部分**遮住。
        ///
        /// 为什么需要这个判据（缺陷 2 的真实根因，与 `_Input` 那条分支**不是同一条路**）：
        ///  · 资产区 / 墓地区的悬浮卡列表（`CardBadgePeek`）、角标展开面板，打开时机全是
        ///    **`_Process` 里的纯几何轮询**（`TickPilePeek` / `TickBadgeHover`），根本不经过 `_Input`
        ///    ⇒ 面板的 `MouseFilter=Stop` 与 `_Input` 放行分支都管不到"它会不会被打开"；
        ///  · 打开之后它在**视觉上**位于面板之下（`ZIndex = Layers.CardHoverPreview(830)` < `Layers.PmPad(910)`），
        ///    但 Godot 4 的 GUI 鼠标命中按**场景树子节点逆序**递归，`z_index` 只影响绘制、不影响命中；
        ///    而 `_badgePeek` 是运行时 `AddChild`（远晚于 `_pmPad`）⇒ 树序在后 ⇒ **先吃掉点击**。
        ///    真机表现就是"列表画在面板下面，却点不到面板"。
        ///
        /// 判据只认"面板自己可见的那块矩形"（`PmPad.ContainsGlobalPoint` 内部已区分展开态的 `_body`
        /// 与收起/拾取态的 `_strip`），因此面板收起成 60px 竖条时也只让出竖条那一条。
        /// </summary>
        private bool PmPadCoversPoint(Vector2 globalPos)
        {
            if (_pmPad == null || !GodotObject.IsInstanceValid(_pmPad)) return false;
            return _pmPad.ContainsGlobalPoint(globalPos);
        }

        /// <summary>
        /// 【2026-11-11·沈断点复核补充】鼠标被 PM 面板遮住时的**统一收尾**（三处轮询共用）。
        ///
        /// 为什么不能各自只做一半：
        ///  · 只在 `TickBadgeHover` 里 `EndHover()`：`TickPilePeek` 的 "鼠标在资产区矩形上就算 inside"
        ///    （`IsMouseInsidePileHost`）会把展开面板**永久保活**，而它 `ClaimExclusive` 期间
        ///    战场整张卡图的悬浮预览全部失效（用户会看成"悬浮预览坏了"）；
        ///  · 只在 `TickBadgePeek` 里 `HideNow()`：胶囊 hover 状态仍残留，鼠标一移出面板边就重新展开。
        /// 三处同源才不会"关了又弹 / 弹了不关"。
        /// </summary>
        private void CollapseHoverPeeks()
        {
            CardBadges.EndHover();
            _pilePeekInside = false;
            _pilePeekHost = null;
            _peekRebuild = null;
            if (_badgePeek != null && GodotObject.IsInstanceValid(_badgePeek) && _badgePeek.Visible)
                _badgePeek.HideNow();
        }

        /// <summary>
        /// 【2026-11-11·沈断点复核补充】取/建展开面板，并把它**钉在 `_pmPad` 之前**的树序位置。
        ///
        /// 为什么必须钉树序：Godot 4 的 GUI 鼠标命中按**场景树子节点逆序**递归，`z_index` 只影响绘制、
        /// 不影响命中（godotengine/godot#85305，官方至今仍是该行为）。而 `_badgePeek` 是**运行时**
        /// `AddChild`，天然排在 `_pmPad`（`_Ready` 里就加了）之后 ⇒ 即使 `ZIndex` 只有 830、画在面板
        /// 下面，也仍然**先吃掉点击**。
        ///
        /// 门禁（`PmPadCoversPoint`）解决"面板展开时不该弹"，这一条解决"同一帧内已经弹出来的也不抢点击"：
        /// 引擎的 `process_events()`（输入）先于 `_Process`（轮询）执行，鼠标刚移进面板的那一帧点下去时，
        /// 门禁还来不及跑 ⇒ 只靠门禁会漏掉这一次。两个视图化的一起上才闭环。
        /// </summary>
        private void EnsureBadgePeek()
        {
            if (_badgePeek != null && GodotObject.IsInstanceValid(_badgePeek))
            {
                PinBadgePeekBelowPad();
                return;
            }
            // 【2026-10-19】注入"可发动"探针：面板只画不判，与场上绿框同一实现（投影优先）
            _badgePeek = new CardBadgePeek
            {
                Name = "CardBadgePeek",
                ActivatableProbe = IsCardActivatableForUi,
                PrepareCard = (ui, inst) =>
                {
                    ui.SetStatsDependencies(_matchClient?.ClientPlayerManager);
                    ui.Setup(inst);
                    ui.SetExternalCostMod(ComputeClientCostMod(inst));
                },
            };
            AddChild(_badgePeek);
            PinBadgePeekBelowPad();
        }

        /// <summary>把展开面板挪到 `_pmPad` **之前**（树序即 GUI 命中优先级，越靠后越先命中）。</summary>
        /// <remarks>
        /// 🔴 【2026-11-12·Web「秘社 hover 立刻卡死」】原来写成
        /// `_badgePeek.MoveChild(_badgePeek, padIndex)` —— **`MoveChild` 的接收者必须是父节点**，
        /// 把面板自己当接收者等于让它移动自己的子节点，而 `_badgePeek` 显然不是它自己的孩子 ⇒
        /// 引擎每帧刷 `ERROR: Child is not a child of this node`，且**树序根本没被钉住**。
        /// 后果：面板（MouseFilter=Stop、ZIndex=830、覆盖一大片战场）留在树序末尾 ⇒
        /// GUI 命中按子节点逆序递归，它先吃掉所有点击；同时 `ClaimExclusive` 期间整卡悬浮预览全被丢弃
        /// ⇒ 玩家看到的就是"鼠标一移到秘社 hover 区域，界面立刻卡死"。桌面只报 ERROR 不崩，
        /// 故所有无头单测与桌面联机一直是绿的，只有真机/浏览器能复现。
        /// `_badgePeek` 由 `EnsureBadgePeek` 用 `AddChild` 挂在本节点（ArenaOl）下 ⇒ 直接用 `MoveChild(...)`。
        /// </remarks>
        private void PinBadgePeekBelowPad()
        {
            if (_badgePeek == null || !GodotObject.IsInstanceValid(_badgePeek)) return;
            if (_pmPad == null || !GodotObject.IsInstanceValid(_pmPad)) return;
            int padIndex = _pmPad.GetIndex();
            if (padIndex <= 0) return;
            if (_badgePeek.GetIndex() < padIndex) return;    // 已经在前面，不用动（每帧调用也别抖）
            MoveChild(_badgePeek, padIndex);                 // 父节点调用：插到面板原位 ⇒ 面板自动后移一位
        }

        /// <summary>
        /// 【2026-10-29 修复·角标 hover 丢失】每帧几何轮询：把"鼠标是否落在某个封印区/附属区胶囊上"
        /// 交给 `CardBadges.TickHover` 判定（矩形轮询，不经 `mouse_entered`）。
        ///
        /// 为什么必须轮询：胶囊是**排版产物**——`SetupCardUI` / `RefreshHostBadge` 会在快照重建、
        /// 成员增减时新建或重排。Godot 的 `mouse_entered` 只在"鼠标移动"的那一刻判定一次，鼠标本来
        /// 就停在卡面上不动时（例如刚结附完一张卡，角标在鼠标底下凭空长出来）**不会补发 enter** ⇒
        /// 玩家看到的就是"角标画在那儿，但悬停毫无反应"。角标还夹在 `__CardRelations`（FullRect
        /// 中间层）里，事件命中额外受兄弟节点/层级影响，脆弱点太多。
        /// 轮询也让展开/收起同源（收起本来就是 `TickBadgePeek` 的矩形轮询），不会半截。
        /// </summary>
        private void TickBadgeHover()
        {
            if (CardPreviewBus.Overlay?.ClickPinned == true || _panning) return;
            if (CardBadges.OnBadgeHover == null && CardBadges.OnBadgeHoverEnd == null) return;

            // 【2026-11-11·用户实测】PM 面板可见区优先：落点被面板遮住时，角标胶囊一律判"离开"。
            // 不这么做的话，鼠标划过展开中的面板，底下胶囊仍被判成"悬停"⇒ 弹出角标面板（830）
            // 压不住面板（910）却因树序在后而抢走点击。
            if (PmPadCoversPoint(GetGlobalMousePosition()))
            {
                CollapseHoverPeeks();
                return;
            }

            // 鼠标不在战场（模态选择窗/切走场景抢走了指针）⇒ 视为离开，避免面板在弹窗底下偷偷展开。
            // 【2026-10-29】`GuiGetHoveredControl()` 为 null 时**不能**当作"离开"：鼠标停在纯 `Ignore`
            // 子树里、或 GUI 还没收到过移动事件时它就是 null（真机日志里出现过 hovered=null / 在战场内=False
            // 紧接着胶囊明明在指针下）⇒ 旧写法会每帧 `EndHover()`，表现为"悬停完全没反应"。
            // 只在"明确落在战场之外（别的窗口/弹窗）"时才结束。
            Viewport vp = GetViewport();
            Control hovered = vp?.GuiGetHoveredControl();
            if (hovered != null && !ReferenceEquals(hovered, this) && !IsAncestorOf(hovered))
            {
                CardBadges.EndHover();
                return;
            }

            CardBadges.TickHover(GetGlobalMousePosition());
        }

        private void TickBadgePeek(double delta)
        {
            if (_badgePeek == null || !GodotObject.IsInstanceValid(_badgePeek) || !_badgePeek.Visible)
            {
                _badgePeekMiss = 0.0;
                return;
            }

            Vector2 mouse = GetGlobalMousePosition();            // 【2026-10-21】面板内成员的悬浮浮层：每帧几何轮询（事件驱动会因 ScrollContainer 滚动
            // 与浮层 MouseFilter=Ignore 必然闪断）。
            // 【2026-11-11·用户实测】PM 面板盖住落点 ⇒ 展开面板立即收起（不等 0.25s）：
            // 它虽然画在面板下面，但树序在 `_pmPad` 之后，GUI 命中会先给它 ⇒ 不收起就一直挡点击。
            if (PmPadCoversPoint(mouse))
            {
                CollapseHoverPeeks();
                _badgePeekMiss = 0.0;
                return;
            }
            _badgePeek.ReconcileAssetTaps();
            _badgePeek.TickMemberHover(mouse);
            bool inside = _badgePeek.HoldOpen || _badgePeek.ContainsGlobalPoint(mouse);
            if (!inside && _badgePeek.Host != null && GodotObject.IsInstanceValid(_badgePeek.Host))
                // 宿主可能是横置卡：用视觉 AABB，否则"未旋转矩形"会让面板在指针已离开视觉卡面后仍不收起、
                // 或反过来在指针还在卡上时误判离开。
                inside = CardLayoutHelper.VisualGlobalRect(_badgePeek.Host).Grow(8f).HasPoint(mouse);
            if (!inside) inside = IsMouseInsidePileHost(mouse);   // 墓地卡以 5px 递增铺开，会超出面板矩形

            if (inside) { _badgePeekMiss = 0.0; return; }

            _badgePeekMiss += delta;
            if (_badgePeekMiss >= 0.25)
            {
                _badgePeek.HideNow();
                _badgePeekMiss = 0.0;
            }
        }

        // ============================================================
        // 【2026-10-19】资产区（折叠成一摞）/ 墓地区：悬停弹卡列表（与单机 Arena 同口径）
        //  · 资产区：`RebuildAssetsInto` 叠成一摞 + 「×N」，悬停整块区弹列表；
        //  · 墓地区：缩略堆视觉不动，悬停弹列表；
        //  · 单击成员：若联机选卡窗正开着 ⇒ `SelectByUid`（只置选中、不提交），否则纯浏览。
        // ============================================================

        private void TickPilePeek(double delta)
        {
            if (CardPreviewBus.Overlay?.ClickPinned == true || _panning) return;
            Vector2 mouse = GetGlobalMousePosition();

            // 【2026-11-11·用户实测·缺陷 2 真正根因】PM 面板可见区优先：落点被面板遮住时，
            // 资产区 / 墓地区**一律不判定命中**，并把已经弹出的列表立即收起。
            //  · 打开时机是这里的纯几何轮询（只判 `AssetCtr(seat).GetGlobalRect()`），
            //    面板的 `MouseFilter=Stop` 与 `_Input` 放行分支都拦不住它 ⇒ 面板展开时列表照样弹；
            //  · 弹出后视觉在面板之下（830 < 910），但树序在 `_pmPad` 之后 ⇒ GUI 命中先给它 ⇒ 吃点击。
            if (PmPadCoversPoint(mouse))
            {
                CollapseHoverPeeks();
                return;
            }

            if (_badgePeek != null && GodotObject.IsInstanceValid(_badgePeek)
                && _badgePeek.Visible && (_badgePeek.HoldOpen || _badgePeek.ContainsGlobalPoint(mouse)))
            {
                _pilePeekInside = true;
                return;
            }

            Control host = null;
            string title = null;
            List<CardInstance> members = null;

            if (TryAssetPile(mouse, out host, out members)) title = "资产（双击横置取费）";
            else if (TryGravePile(mouse, out host, out members)) title = "墓地";
            else if (TryScorePile(mouse, out host, out members)) title = "分数区";

            if (host == null)
            {
                // 指针穿过面板和资产区之间的空隙时，保留快照刷新回调。
                if (_badgePeek?.Visible != true)
                {
                    _pilePeekInside = false;
                    _pilePeekHost = null;
                    _peekRebuild = null;
                }
                return;
            }

            if (_pilePeekInside && ReferenceEquals(host, _pilePeekHost) && _badgePeek?.Visible == true) return;
            OpenPilePeek(host, title, members);
        }

        private void OpenPilePeek(Control host, string title, List<CardInstance> members)
        {

            _pilePeekInside = true;
            _pilePeekHost = host;
            OpenExclusivePeek();
            // 【2026-11-11】同角标路径：无条件取/建 + 钉树序（见 EnsureBadgePeek 注释）
            EnsureBadgePeek();
            // 【2026-10-19 修复·JC085】资产/墓地列表的**双击出口**不能是空实现：
            // 墓地「墓地行动」卡（`PlayableFromGraveyard`）双击走 `OnGraveyardPlayRequested`（上行打出意图，
            // 服务端校验），其它走 `OnAttachmentDoubleClicked`（上行激活意图）。旧 `_ => { }` 让 JC085 发不动。
            _badgePeek.ShowNear(host, title, members, OnPileMemberPicked, OnPileMemberActivated);
            // 【2026-10-30】记住"怎么重建本面板"：横置取费后服务端快照回来会重建资产容器，
            // 面板里的镜像卡会停在旧横置状态 ⇒ 由 `RefreshPeekIfOpen` 用同一份参数原地重建。
            var rebuiltHost = host;
            var rebuiltTitle = title;
            _peekRebuild = () =>
            {
                if (rebuiltHost == null || !GodotObject.IsInstanceValid(rebuiltHost)) return;
                var fresh = CollectCardInstances(rebuiltHost);
                if (fresh.Count == 0) { _badgePeek?.HideNow(); return; }
                _badgePeek.ShowNear(rebuiltHost, rebuiltTitle, fresh, OnPileMemberPicked, OnPileMemberActivated);
            };
            _badgePeekMiss = 0.0;
            GD.Print($"[ArenaOl] 堆叠区悬停展开：{title} {members.Count} 张");
        }

        private bool TryAssetPile(Vector2 mouse, out Control host, out List<CardInstance> members)
        {
            host = null; members = null;
            for (int seat=1; seat<=2; seat++)
            {
                var ctr = AssetCtr(seat);
                if (ctr == null || !GodotObject.IsInstanceValid(ctr)) continue;
                if (!ctr.GetGlobalRect().HasPoint(mouse)) continue;
                var list = CollectCardInstances(ctr);
                // 【2026-10-30 用户口径】"1 张时也要弹出 hover 面板"——否则资产区只剩 1 张时
                // 双击横置取费根本没有入口（原先门槛是 ≥2 张）。
                if (list.Count < 1) continue;
                host = ctr; members = list;
                return true;
            }
            return false;
        }

        private bool TryGravePile(Vector2 mouse, out Control host, out List<CardInstance> members)
        {
            host = null; members = null;
            for (int seat=1; seat<=2; seat++)
            {
                var zone = GraveZoneOf(seat);
                if (!GodotObject.IsInstanceValid(zone) || zone.GetCards().Count < 2) continue;
                bool inside = zone.GetGlobalRect().Grow(8f).HasPoint(mouse);
                if (!inside)
                {
                    foreach (var c in zone.GetCards())
                    {
                        if (!GodotObject.IsInstanceValid(c) || c.GetParent() != zone) continue;
                        if (c.GetGlobalRect().HasPoint(mouse)) { inside = true; break; }
                    }
                }
                if (!inside) continue;
                var list = CollectCardInstances(zone);
                if (list.Count < 2) continue;
                host = zone; members = list;
                return true;
            }
            return false;
        }

        private bool TryScorePile(Vector2 mouse, out Control host, out List<CardInstance> members)
        {
            host = null; members = null;
            for (int seat=1; seat<=2; seat++)
            {
                var container = ScoreCtr(seat);
                if (container == null || !container.GetGlobalRect().HasPoint(mouse)) continue;
                var cards = CollectCardInstances(container);
                if (cards.Count == 0) continue;
                host = container;
                members = cards;
                return true;
            }
            return false;
        }

        private List<CardInstance> CollectCardInstances(Control container)
        {
            var list = new List<CardInstance>();
            foreach (Node ch in container.GetChildren())
            {
                if (ch is CardUI c && GodotObject.IsInstanceValid(c) && c.Instance != null) list.Add(c.Instance);
                else if (ch is AreaCardUI area && !string.IsNullOrEmpty(area.InstanceUid)
                    && _matchClient?.ClientCardManager?.GetInstance(area.InstanceUid) is CardInstance scored)
                    list.Add(scored);
            }
            return list;
        }

        private bool IsMouseInsidePileHost(Vector2 mouse)
        {
            var host = _pilePeekHost;
            if (host == null || !GodotObject.IsInstanceValid(host)) return false;
            if (host.GetGlobalRect().Grow(8f).HasPoint(mouse)) return true;
            foreach (Node ch in host.GetChildren())
                if (ch is CardUI c && GodotObject.IsInstanceValid(c) && c.GetGlobalRect().HasPoint(mouse))
                    return true;
            return false;
        }

        /// <summary>
        /// 浮层列表单击（角标展开面板 / 资产区 / 墓地区共用）：有联机选卡窗 ⇒ 只置选中（不提交）；
        /// 否则纯浏览（联机对手的区还可看但不可改）。**单击不会关闭面板**——双击要靠它留住第二次按下。
        /// </summary>
        private void OnPileMemberPicked(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return;
            if (_onlinePickWindow != null && GodotObject.IsInstanceValid(_onlinePickWindow))
            {
                _onlinePickWindow.SelectByUid(uid);
                GD.Print($"[ArenaOl] 浮层列表点选 {uid}（置选中，不提交）");
                return;
            }
            // 没有选卡窗＝纯浏览，**不收起面板**（双击的第一次按下就是这次单击）。留日志便于排查。
            GD.Print($"[ArenaOl] 浮层列表单击 {uid}（纯浏览；双击＝发动激活能力）");
        }

        /// <summary>
        /// 列表里双击 ⇒ 按卡所处区域分派到正确的联机链路（与"场上双击那张卡"同一出口）：
        ///  · 墓地 + `PlayableFromGraveyard`（JC085 等「墓地行动」）→ `OnGraveyardPlayRequested`；
        ///  · 其余（资产区角色激活等）→ `OnAttachmentDoubleClicked`（上行激活意图，服务端校验）。
        /// 面板先收起，避免浮层压住随后弹出的选择窗。
        /// </summary>
        private void OnPileMemberActivated(CardUI ui)
        {
            if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) return;
            var inst = ui.Instance;

            // 【2026-10-30 用户口径】资产面板双击＝**横置取费**（先于"发动能力"判定）：
            // 面板**保持打开**（方便连着横置多张），且不收起浮层 ⇒ 本分支必须早于下面的 HideNow。
            //
            // 【WM086·2026-12-01 用户口径】资产区里"被授予了打出许可"的卡（投影 `AssetPlayUids`，
            // 如隔空御物「可从本方资产区打出」）与自己"横置产 1 费"是**两条都合法的手势** ⇒
            // 必须**问玩家**选哪条，不能由客户端替玩家猜。分派逻辑收在 `OnAssetZoneDoubleClick`。
            if (inst.CurrentZone == CardZone.AssetZone)
            {
                OnAssetZoneDoubleClick(ui);
                return;
            }

            if (TryTapForTemporaryManaByDoubleClick(ui, "资产面板")) return;

            // 【WM010·2026-11-30】「可推进」计划：双击＝付费推进（面板保持打开，便于连续推进）。
            if (TryAdvancePlanByDoubleClick(ui, "浮层列表")) return;

            _badgePeek?.HideNow();

            if (inst.CurrentZone.IsGraveyardLike() && IsGraveyardPlaySource(inst))
            {
                GD.Print($"[ArenaOl] 浮层列表双击（墓地行动）：{inst.PlayerTemplate.CardName}（{inst.UID}）");
                OnGraveyardPlayRequested(ui);
                return;
            }

            GD.Print($"[ArenaOl] 浮层列表双击激活：{inst.PlayerTemplate?.CardName}（{inst.UID}）");
            OnAttachmentDoubleClicked(ui);
        }

        /// <summary>
        /// 【JZ-F03·2026-11-24】墓地卡"可否正面打出"的**唯一 UI 判据**（双击 / 高亮 / 提交前门禁共用）。
        ///
        /// 来源资格有两种：印刷 `PlayableFromGraveyard`（JC085 类）与**效果授予**的 `PlayPermissionZone`
        /// （JZ052 大维齐尔迈哈穆德「你可以从墓地中正面打出【死】领域的角色牌」、CQ014 盖罗涅类）。
        /// 后者只存在于服务端 `EffectEngine` 的许可表里 ⇒ 客户端拿不到，旧写法只看印刷标志，
        /// 表现为"JZ052 在场、墓地里的【死】角色双击毫无反应"（用户报障）。
        ///
        /// 现在以服务端投影 `GameViewSnap.GraveyardPlayUids` 为准（逐座位、含两种来源）；
        /// **没有投影**（单机本地主控 / 旧快照）时退回印刷标志——单机端本身就是服务端，
        /// 后续 `CanPlayFromGraveyardNow` 仍会走权威 `HasPlaySourcePermission` 复检。
        /// </summary>
        private bool IsGraveyardPlaySource(CardInstance inst)
        {
            if (inst == null || !inst.CurrentZone.IsGraveyardLike()) return false;
            var view = ClientLegalityView;
            if (view?.GraveyardPlayUids != null) return view.GraveyardPlayUids.Contains(inst.UID);
            return inst.PlayerTemplate?.PlayableFromGraveyard == true;
        }

        /// <summary>
        /// 【WM086·2026-12-01】资产区卡"可否正面打出"的唯一 UI 判据。
        ///
        /// 许可来自效果声明（`PlayPermissionZone="资产区"` + `PlayPermissionSelfOnly` + 前提
        /// 「你操控超能力者」），只在服务端 `EffectEngine` 里 ⇒ 客户端拿不到，只能读投影
        /// `GameViewSnap.AssetPlayUids`（逐座位、由 `HasPlaySourcePermission` 算出）。
        ///
        /// **没有投影时一律不算可打出**（与墓地那条不同：墓地有印刷标志 `PlayableFromGraveyard` 可兜底，
        /// 资产区没有对应印刷字段，猜"能打"会让玩家点出一个必被服务端拒的手势）。
        /// 单机主控/旧快照下资产区卡因此仍只走横置取费——这是可接受的降级：少一个手势，不会误操作。
        /// </summary>
        private bool IsAssetPlaySource(CardInstance inst)
        {
            if (inst == null || inst.CurrentZone != CardZone.AssetZone) return false;
            return ClientLegalityView?.AssetPlayUids?.Contains(inst.UID) == true;
        }

        /// <summary>
        /// 【WM086·2026-12-01 用户口径】横置取费的**三态判据**（弹窗决策与执行共用一份，不许各写一半）。
        ///
        /// 口径（用户确认）：只有两类卡能"横置换临时费用"——**资产区**的卡（规则 3.3，每张 1 点）与
        /// **"横置后只产临时费用"的附属**（JC115 备用资金类，产费数取卡文；判定收口在
        /// `ActivateEligibility.GetTapTemporaryManaAmount`）。其余带横置代价的附属（JC020/039/053/082/
        /// 117/012/025/019 等）横置产出的是别的效果 ⇒ `NotApplicable`，仍然走发动能力。
        ///
        /// 为什么要有 `Tapped` 与 `NoPriority` 的区分：这两种情况在**执行侧**处理完全不同——
        /// `Tapped` 必须交回原链路（已横置≠整卡禁用，JC020 已横置仍能『牺牲本角色』）；
        /// `NoPriority` 必须**吞掉手势**（玩家点了取费，不该反而发动能力）。混成一个 bool 就会改坏其中一边。
        /// </summary>
        private enum TapForManaState
        {
            /// <summary>这张卡横置不产费（或不在可产费的区）⇒ 与本手势无关。</summary>
            NotApplicable,
            /// <summary>产费本身合法，但卡已横置 ⇒ 本回合不能再产（仍可能发动别的能力）。</summary>
            Tapped,
            /// <summary>产费本身合法，但行动权不在控制者手里。</summary>
            NoPriority,
            /// <summary>可以执行。</summary>
            Ready,
        }

        private TapForManaState GetTapForManaState(CardInstance inst, out int manaGain, out string reason)
        {
            manaGain = 0;
            reason = null;
            if (inst == null || inst.PlayerTemplate == null)
            {
                reason = "卡实例为空";
                return TapForManaState.NotApplicable;
            }

            manaGain = inst.CurrentZone == CardZone.AssetZone
                ? 1
                : ActivateEligibility.GetTapTemporaryManaAmount(inst);
            if (manaGain <= 0)
            {
                reason = "这张卡横置产出的是其它效果，不产临时费用";
                return TapForManaState.NotApplicable;
            }

            if (inst.IsTapped)
            {
                reason = "已横置，本回合不能再产费";
                return TapForManaState.Tapped;
            }

            var tm = _matchClient?.ClientTurnManager;
            int owner = inst.ControllerId;
            if (tm != null && tm.PriorityPlayerId != owner)
            {
                reason = $"行动权在玩家{tm.PriorityPlayerId}（这张卡的控制者是玩家{owner}）";
                return TapForManaState.NoPriority;
            }
            return TapForManaState.Ready;
        }

        /// <summary>
        /// 【WM086·2026-12-01 用户口径】资产区卡双击的**唯一分派点**：可能同时是「打出」与「横置产费」。
        ///
        /// 用户原文：「需要双击弹出是横置产 1 费还是打出 WM086 的选择，玩家选择后打出」。
        /// 由此得到的三条分支：
        ///  · 两条都成立 ⇒ **弹二选一窗**（`AssetGestureChoiceWindow`），绝不替玩家猜：
        ///    旧实现"可打出优先"会把只想取费的玩家硬推进打出流程（还得再取消一次）；
        ///  · 只有一条成立 ⇒ 直接执行、不弹窗（只有一个可用按钮的窗＝纯噪音，且多一次点击）；
        ///  · 都不成立 ⇒ **无动作、面板保持打开**，并把原因写进日志（别让玩家以为卡坏了）。
        ///
        /// 资产区**没有**"可发动效果"可退：`EffectEngine.IsEffectActiveInZone` 的默认生效区是
        /// 争夺区（角色）/ 结附目标（附属），全卡池只有 WM086 这类**打出许可**声明在资产区，
        /// 所以这里不能掉进 `OnAttachmentDoubleClicked`（那条路列出的能力在资产区根本不生效，
        /// 玩家点下去必被服务端拒，还会把面板收掉）。
        /// </summary>
        private void OnAssetZoneDoubleClick(CardUI ui)
        {
            var inst = ui?.Instance;
            if (inst == null || inst.CurrentZone != CardZone.AssetZone) return;

            bool canPlay = CanPlayFromAssetNow(inst, out string playBlock);
            if (_badgePeek?.AwaitingTap(inst.UID) == true) return;
            var tapState = GetTapForManaState(inst, out int tapGain, out string tapReason);
            bool canTap = tapState == TapForManaState.Ready;

            if (inst.ControllerId == _viewSeat && ActivateEligibility.HasAssetScopedActivation(inst))
            {
                var abilities = CollectOnlineActivateAbilities(inst).Where(e => e.Scope == ZoneScope.AssetZone).ToList();
                bool canActivate = abilities.Any(e => !IsActivationEffectDisabled(inst, e));
                if (canTap && abilities.Count > 0)
                {
                    ShowAssetActivationGestureChoice(inst, abilities[0], tapGain, canActivate);
                    return;
                }
                if (canActivate)
                {
                    ActivateFromAssetByUid(inst.UID);
                    return;
                }
            }
            if (canTap && IsAssetPlaySource(inst))
            {
                ShowAssetGestureChoice(inst, tapGain, canPlay, playBlock);
                return;
            }
            if (canPlay)
            {
                TryPlayFromAsset(inst);
                return;
            }
            if (canTap)
            {
                TryTapForTemporaryMana(inst, "资产面板");
                return;
            }

            GD.Print($"[ArenaOl] 资产面板双击：{inst.PlayerTemplate?.CardName}（{inst.UID}）"
                     + (inst.IsTapped ? "已横置，不能再产费" : $"不可取费（{tapReason}）")
                     + "；本卡也没有可用的打出许可 → 无动作，面板保持打开");
        }

        /// <summary>当前正在显示的资产手势二选一窗（同屏只留一个，避免连点叠窗）。</summary>
        private AssetGestureChoiceWindow _assetGestureWindow;

        private void ShowAssetActivationGestureChoice(CardInstance inst, EffectData ability, int tapGain, bool canActivate)
        {
            if (_assetGestureWindow != null && GodotObject.IsInstanceValid(_assetGestureWindow)) return;

            string uid = inst.UID;
            string name = inst.PlayerTemplate?.CardName ?? uid;
            var win = new AssetGestureChoiceWindow();
            AddChild(win);
            win.OnClosed = () => { _assetGestureWindow = null; };
            win.Init(title: $"「{name}」",
                playLabel: "发动资产区行动" + (canActivate ? "" : EffectDisabledReason(inst, ability)),
                playDisabled: !canActivate,
                tapLabel: $"横置「{name}」产 {tapGain} 点临时费用",
                tapDisabled: false,
                onPlay: () => ActivateFromAssetByUid(uid),
                onTap: () => TapAssetForTemporaryManaByUid(uid),
                cancelLabel: "取消");
            _assetGestureWindow = win;
            WindowCenter.PopupCentered(win);
        }

        private void ActivateFromAssetByUid(string uid)
        {
            var inst = FindInstanceInAllZones(uid);
            if (!ActivateEligibility.HasAssetScopedActivation(inst) || inst.ControllerId != _viewSeat) return;
            var abilities = CollectOnlineActivateAbilities(inst).Where(e => e.Scope == ZoneScope.AssetZone).ToList();
            if (!abilities.Any(e => !IsActivationEffectDisabled(inst, e))) return;
            _badgePeek?.HideNow();
            if (abilities.Count == 1) ChooseActivationAbility(inst, abilities[0]);
            else ShowOnlineEffectChoice(inst, abilities);
        }

        /// <summary>
        /// 弹「打出 / 横置产费」二选一窗。回调只带 **UID**：窗是非阻塞的，玩家可能等一会儿才点，
        /// 期间来了快照会整批换掉 `CardInstance`/`CardUI`，存实例就是存了个野指针。
        /// </summary>
        private void ShowAssetGestureChoice(CardInstance inst, int tapGain, bool canPlay, string playBlock)
        {
            if (_assetGestureWindow != null && GodotObject.IsInstanceValid(_assetGestureWindow)) return;

            string uid = inst.UID;
            string name = inst.PlayerTemplate?.CardName ?? uid;
            var win = new AssetGestureChoiceWindow();
            AddChild(win);
            win.OnClosed = () => { _assetGestureWindow = null; };
            win.Init(
                title: $"「{name}」",
                playLabel: canPlay ? $"从资产区打出「{name}」" : $"从资产区打出（{playBlock}）",
                playDisabled: !canPlay,
                tapLabel: $"横置「{name}」产 {tapGain} 点临时费用",
                tapDisabled: false,
                onPlay: () => PlayFromAssetWithAutoTap(uid),
                onTap: () => TapAssetForTemporaryManaByUid(uid),
                hint: "这张牌同时满足「可直接打出」与「可横置产费」，请选择本次双击的意图：");
            _assetGestureWindow = win;
            WindowCenter.PopupCentered(win);
            GD.Print($"[ArenaOl] 资产区双击：{name}（{uid}）弹二选一窗（可打出={canPlay}）");
        }

        /// <summary>
        /// 用当前座位的来源许可、阶段门禁和目标投影判断是否能开始资产区打出。
        /// </summary>
        private bool CanPlayFromAssetNow(CardInstance inst, out string reason)
        {
            reason = null;
            if (inst?.CurrentZone != CardZone.AssetZone || !IsAssetPlaySource(inst)
                || inst.ControllerId != _viewSeat || _matchClient == null)
            {
                reason = "没有可用的打出许可";
                return false;
            }
            var tm = _matchClient.ClientTurnManager;
            if (tm != null && !tm.CheckPlayCardGate(inst.ControllerId, inst.UID, out reason, out _, fullAuthority: false))
                return false;

            if (ClientLegalityView?.AssetPlayBlockReasons?.TryGetValue(inst.UID, out reason) == true)
                return false;
            return true;
        }

        /// <summary>
        /// 【WM086·2026-12-01 用户口径】选「打出」后：**未横置的先自动横置产 1 点临时费用**，再打出。
        ///
        /// 用户原文：「如果玩家选择从资产区打出未横置的 WM086，需要先自动横置 WM086 产生一点临时费用」。
        /// 顺序不能反：横置要先入费用池，后面的 `PlayCard` 费用门禁才看得见这 1 点
        ///（WM086 印刷费用 3，资产区横置正是它自己的第 3 点来源）。
        ///
        /// 为什么两条意图可以连着发：`TapForMana` 与 `PlayCard` 走**同一会话的同一通道**，
        /// 服务端按到达顺序串行处理 ⇒ 横置一定先落账、再判费用；`TapForMana` 也不改变行动权
        ///（`TryTapForTemporaryMana` 只重置让过窗口）⇒ 第二条意图仍持权。
        ///
        /// 已横置时**不再补一次**：那只会换来一条"该卡已横置"的服务端拒绝，白给玩家一个错误弹窗。
        /// </summary>
        private void PlayFromAssetWithAutoTap(string uid)
        {
            var inst = FindInstanceInAllZones(uid);
            if (inst == null || inst.CurrentZone != CardZone.AssetZone)
            {
                ShowNoticeWindow("这张牌已经不在你的资产区。");
                return;
            }

            if (!CanPlayFromAssetNow(inst, out string reason))
            {
                ShowNoticeWindow($"不能打出「{inst.PlayerTemplate?.CardName}」：{reason}");
                return;
            }
            var state = GetTapForManaState(inst, out int gain, out string tapReason);
            switch (state)
            {
                case TapForManaState.Ready:
                    if (!SendIntentWithSeat(inst.ControllerId, PlayerIntent.Kind.TapForMana, inst.UID,
                            PlayerIntent.AssetPlayPreparation))
                    {
                        ShowNoticeWindow("无法横置取费（没有本方会话）。");
                        return;
                    }
                    GD.Print($"[ArenaOl] 资产区打出前自动横置取费：{inst.PlayerTemplate?.CardName}" +
                             $"（{inst.UID}）＋{gain} 临时费用");
                    break;
                case TapForManaState.NoPriority:
                    // 行动权已经不在了：此刻打出必被拒，连横置都不该做（否则白横一张卡）。
                    ShowNoticeWindow($"不能打出「{inst.PlayerTemplate?.CardName}」：{tapReason}");
                    return;
                case TapForManaState.Tapped:
                    // 早就横着了 ⇒ 不再补横置，仍可尝试打出（费用够不够由服务端判）。
                    break;
            }

            // 横置意图发出后重取一次实例：服务端可能在同一帧回推快照、整批换掉 `CardInstance`。
            inst = FindInstanceInAllZones(uid) ?? inst;
            TryPlayFromAsset(inst);
        }

        /// <summary>二选一窗的「横置产费」回调：按 UID 重取实例（窗可能挂了一会儿，实例可能已被快照换掉）。</summary>
        private void TapAssetForTemporaryManaByUid(string uid)
        {
            var inst = FindInstanceInAllZones(uid);
            if (inst == null || inst.CurrentZone != CardZone.AssetZone)
            {
                ShowNoticeWindow("这张牌已经不在你的资产区。");
                return;
            }
            TryTapForTemporaryMana(inst, "资产面板");
        }

        /// <summary>
        /// 【WM086·2026-12-01】从资产区打出（不负责横置；自动横置在 `PlayFromAssetWithAutoTap`）。
        ///
        /// 为什么复用 `BeginOnlinePlayCardTargetSelection`：打出后的目标呈现（地区/玩家/多目标/卡目标）
        /// 对"从手牌打"和"从资产区打"是同一件事，只是来源区不同。WM086 的目标是「你墓地中的装备附属牌」
        /// ⇒ 走那条链路的卡目标分支：候选取服务端投影 `PlayTargets`（`LegalityProjection` 已把资产区源
        /// 并入 `playSources`），呈现为卡面选卡窗，选中后上行 `PlayCard{targetCardUid}`。
        /// 另起一套窗只会有两份判据，迟早走岔。
        /// </summary>
        private bool TryPlayFromAsset(CardInstance inst)
        {
            if (!CanPlayFromAssetNow(inst, out string reason))
            {
                ShowNoticeWindow($"不能打出「{inst?.PlayerTemplate?.CardName}」：{reason}");
                return false;
            }

            GD.Print($"[ArenaOl] 资产面板双击（从资产区打出）：{inst.PlayerTemplate.CardName}（{inst.UID}）");
            if ((inst.EffectiveCategoryFlag & CardCategory.Character) != 0)
                BeginOnlinePlayAreaSelection(inst);
            else
                BeginOnlinePlayCardTargetSelection(inst);
            return true;
        }

        /// <summary>
        /// 【2026-10-30 用户口径】双击横置取费（临时费用）：命中返回 true（已消费本次双击），否则 false 交回原链路。
        /// 判据见 <see cref="GetTapForManaState"/>（资产区 1 点 / JC115 类附属按卡文），此处只负责落地。
        /// </summary>
        private bool TryTapForTemporaryManaByDoubleClick(CardUI ui, string origin)
            => TryTapForTemporaryMana(ui?.Instance, origin);

        private bool TryTapForTemporaryMana(CardInstance inst, string origin)
        {
            if (inst == null || _matchClient == null) return false;

            var state = GetTapForManaState(inst, out int manaGain, out string reason);
            switch (state)
            {
                case TapForManaState.NotApplicable:
                case TapForManaState.Tapped:
                    // 只是**这条路**走不通，交回原链路 ⇒ 仍可发动"不依赖横置自身"的能力
                    //（如 JC020 已横置仍能『牺牲本角色』）。⚠ 已横置不是整卡禁用。
                    return false;
                case TapForManaState.NoPriority:
                    GD.Print($"[ArenaOl] 横置取费忽略：{inst.PlayerTemplate?.CardName} → {reason}");
                    return true;   // 已消费：玩家点了取费，不该反而发动能力
            }

            int owner = inst.ControllerId;
            if (!SendIntentWithSeat(owner, PlayerIntent.Kind.TapForMana, inst.UID))
            {
                GD.Print($"[ArenaOl] 横置取费忽略：没有座位 {owner} 的会话（纯联机下对手的资产不可操作）");
                return true;
            }
            GD.Print($"[ArenaOl] {origin} 双击横置取费：{inst.PlayerTemplate?.CardName}（{inst.UID}）+{manaGain} 临时费用");
            return true;
        }

        /// <summary>
        /// 【WM010·2026-11-30】双击「可推进」的计划 ⇒ **付费推进 1 步**（1 点法力、放 1 枚推进标志）。
        ///
        /// 与横置取费/发动能力的关系：
        ///  · 推进是**标准行动能力**：不入堆叠、不可被响应，也**不是**发动效果 ⇒ 不能走 `OnAttachmentDoubleClicked`
        ///    （那条路要求"有可发动的激活能力"，计划卡没有 ⇒ 用户看到的就是"双击毫无反应"）；
        ///  · 是否可推进以服务端投影 `GameViewSnap.AdvancePlanUids` 为准（判据唯一实现在
        ///    `TurnManager.CanAdvancePlan`：步骤归属/行动权/原子锁/堆叠/归属秘社/费用）。无投影（单机主控/旧快照）时
        ///    退回"本方控制 + 卡面可推进"，提交后服务端仍会复检；
        ///  · 不可推进时**不吞掉双击**，除非这张卡确实没有别的可发动能力（否则玩家点了毫无反馈）。
        ///
        /// 【2026-12-03·S01】**推进与发动能力并列时不许替玩家猜**：WM092「计划：神秘学研究」这类卡
        /// 同时具备「标准推进」与「快速行动：牺牲本卡」两条**都合法**的手势，旧实现只要推进合法就直接提交推进
        /// 并 `return true`，快速行动那条**永远没有入口**（用户反馈"快速行动点了没反应"）。
        /// 现在：两条都合法 ⇒ 弹二选一窗；只有一条合法 ⇒ 走那一条；两条都不合法 ⇒ 沿用原提示、不弹窗。
        /// </summary>
        private bool TryAdvancePlanByDoubleClick(CardUI ui, string origin)
        {
            var inst = ui?.Instance;
            if (inst == null || _matchClient == null) return false;
            if (inst.CurrentZone is not (CardZone.AttachedZone or CardZone.AreaZone)) return false;
            if (inst.PlayerTemplate?.CanAdvance != true) return false;   // 卡面没写「可推进」⇒ 与推进无关

            var view = ClientLegalityView;
            bool canAdvance = view?.AdvancePlanUids != null
                ? view.AdvancePlanUids.Contains(inst.UID)
                : inst.EffectiveControllerId == _actingSeat;
            bool canActivate = HasActivatableAbilityOnCard(inst);

            // 两条手势都合法 ⇒ 必须问玩家（服务端不知道玩家双击想干什么）
            if (canAdvance && canActivate)
            {
                ShowPlanGestureChoice(inst);
                return true;
            }

            if (!canAdvance)
            {
                // 有别的可发动能力就交回原链路（避免把"发动能力"一起吞掉）
                if (canActivate) return false;
                GD.Print($"[ArenaOl] {origin} 双击推进忽略：{inst.PlayerTemplate?.CardName} 当前不可推进" +
                         "（步骤归属/行动权/原子操作/堆叠/归属秘社/费用之一不满足）");
                return true;
            }

            SubmitAdvancePlan(inst, origin);
            return true;
        }

        /// <summary>
        /// 提交一次推进意图（唯一出口：双击直推与二选一窗都走这里，避免两处各拼一次）。
        /// 返回是否真的发出（无会话时 `SendIntentWithSeat` 会拒）。
        /// </summary>
        private bool SubmitAdvancePlan(CardInstance inst, string origin)
        {
            if (inst == null) return false;
            int owner = inst.EffectiveControllerId;
            if (!SendIntentWithSeat(owner, PlayerIntent.Kind.AdvancePlan, inst.UID)) return false;
            _revealToast?.PushText("推进计划 · 不入堆叠，不可响应");
            GD.Print($"[ArenaOl] {origin} 双击推进：{inst.PlayerTemplate?.CardName}（{inst.UID}）→ 付 1 费放 1 枚推进标志");
            return true;
        }

        /// <summary>
        /// 【S01】这张卡此刻有没有**真的可发动**的激活类能力。
        ///
        /// 判据取服务端投影 `ActivationAbilitySnap.Activatable`（`ActivateEligibility.CanActivateEffect`
        /// 的权威结论，含费用/次数/横置/目标候选等 12 条门禁）。**不能用"能力条目数 > 0"**：
        /// `CollectOnlineActivateAbilities` 会把**不可发动**的能力也列出来（客户端要靠它置灰显示），
        /// 拿它当"可发动"会让每一次双击都弹二选一窗，白送一个永远失败的选项。
        /// 无投影（单机主控/旧快照）时才退回条目数——单机端本身就是服务端，后续复检仍会拦。
        /// </summary>
        private bool HasActivatableAbilityOnCard(CardInstance inst)
        {
            if (inst == null) return false;
            var view = ClientLegalityView;
            if (view?.ActivationAbilities != null)
            {
                foreach (var a in view.ActivationAbilities)
                    if (a != null && a.SourceUid == inst.UID && a.Activatable) return true;
                return false;
            }
            return CollectOnlineActivateAbilities(inst).Count > 0;
        }

        /// <summary>当前正在显示的计划手势二选一窗（同屏只留一个）。</summary>
        private AssetGestureChoiceWindow _planGestureWindow;

        /// <summary>
        /// 【S01】弹「推进 / 发动快速行动能力」二选一窗。
        ///
        /// 回调只带 **UID**：窗是非阻塞的，玩家可能等一会儿才点，期间来了快照会整批换掉
        /// `CardInstance`/`CardUI`，存实例就是存了个野指针（与资产区二选一窗同一条纪律）。
        /// 取消（第三个按钮或标题栏 ×）⇒ **零提交**：不发任何意图、不扣费、不发动。
        /// </summary>
        private void ShowPlanGestureChoice(CardInstance inst)
        {
            if (_planGestureWindow != null && GodotObject.IsInstanceValid(_planGestureWindow)) return;

            string uid = inst.UID;
            string name = inst.PlayerTemplate?.CardName ?? uid;
            var win = new AssetGestureChoiceWindow();
            AddChild(win);
            win.OnClosed = () => { _planGestureWindow = null; };
            win.Init(
                title: $"「{name}」",
                playLabel: "推进计划（付 1 点费用，放 1 枚推进标志）",
                playDisabled: false,
                tapLabel: $"发动「{name}」的快速行动能力",
                tapDisabled: false,
                onPlay: () => AdvancePlanByUid(uid),
                onTap: () => ActivateAbilityByUid(uid),
                hint: "这张计划同时满足「推进」与「发动能力」，请选择本次双击的意图：",
                cancelLabel: "取消（什么也不做）");
            _planGestureWindow = win;
            WindowCenter.PopupCentered(win);
            GD.Print($"[ArenaOl] 计划双击：{name}（{uid}）弹二选一窗（推进＋可发动能力都合法）");
        }

        private void AdvancePlanByUid(string uid)
        {
            var inst = FindInstanceInAllZones(uid);
            if (inst == null || inst.CurrentZone is not (CardZone.AttachedZone or CardZone.AreaZone)
                || inst.PlayerTemplate?.CanAdvance != true)
            {
                ShowNoticeWindow("这张计划已经不在场上。");
                return;
            }
            if (!SubmitAdvancePlan(inst, "二选一窗"))
                ShowNoticeWindow("推进没有发出去（当前没有可用会话）。");
        }

        private void ActivateAbilityByUid(string uid)
        {
            var ui = FindCardUiByUid(uid);
            if (ui?.Instance == null)
            {
                ShowNoticeWindow("这张牌已经不在场上。");
                return;
            }
            OnAttachmentDoubleClicked(ui);
        }

        /// <summary>
        /// 【2026-10-30】快照应用后原地刷新悬停面板（横置取费会让面板里的镜像卡停在旧横置态）。
        /// 面板本体的开关时机仍由 `TickBadgePeek`/`TickPilePeek` 的矩形轮询决定，这里只换内容。
        /// </summary>
        private void RefreshPeekIfOpen()
        {
            if (_badgePeek == null || !GodotObject.IsInstanceValid(_badgePeek) || !_badgePeek.Visible) return;
            _peekRebuild?.Invoke();
        }

        /// <summary>收到服务端快照：仅入队（同帧多份自动合并），由 <see cref="_Process"/> 在安全时机应用。</summary>
        private void OnSnapshotReceived(GameSnapshot snap)
        {
            if (snap == null) return;
            // 按收到的对局标识复位，不等堆叠动画和快照播放队列排空，也不随切视角收起。
            if (!string.IsNullOrEmpty(snap.PublicHistoryMatchId) && snap.PublicHistoryMatchId != _toolsMatchId)
            {
                _toolsMatchId = snap.PublicHistoryMatchId;
                DisarmPmPick();
                if (_pmPad?.IsOpen == true) _pmPad.SetCollapsed(true);
                _historyDrawer?.Close();
                _matchSettings?.YieldToMatch();
            }
            if (_passPrompt != null && !SamePassWindow(snap)) CancelPassPrompt();
            ObserveTimeline(snap);
            if (snap.CurrentPhase == (int)TurnManager.TurnPhase.Mulligan || snap.TurnCount > 0)
                ForgetOpeningPick();
            ObservePhase(snap);
            RefreshPassDestination(snap);
            if (_choosingHandArea != null && (snap.PriorityPlayerId != _actingSeat || snap.ActionWindowLocked
                || !LocalHandCard(_choosingHandArea) || _choosingHandArea.Instance != _activationTargetSource))
                ClearActivationTargetSelection();
            _historyDrawer?.ObserveBaseline(snap, _viewSeat);
            if (!_hasPublicToastBaseline)
            {
                _hasPublicToastBaseline = true;
                foreach (var ev in snap.PublicHistory ?? new())
                    if (ev != null && ev.Seq > _publicToastBaseline) _publicToastBaseline = ev.Seq;
            }
            if (!_revealBaselineInitialized)
            {
                // 初始化用收到的首帧。渲染队列可能合并首帧和首条实时展示。
                _revealBaselineInitialized = true;
                foreach (var reveal in snap.RevealLog ?? new())
                    if (reveal != null && reveal.Seq > _lastRevealSeq) _lastRevealSeq = reveal.Seq;
            }
            _snapshotQueue.Enqueue(snap);
            ObserveStackCardVisits(snap);
            // 【触发排序窗口·状态同步】快照到达时，若排序窗口已不可见（可能已被"列表为空"静默关闭），
            // 清理本地引用，避免悬挂；排序窗口的自动关闭判定已在窗口内部由界面状态驱动
            // （OnlineTriggerOrderWindow.TryAutoCloseIfEmpty），此处只做引用清理。
            PollOnlineTriggerOrderWindowClosed();
        }

        /// <summary>
        /// 清理已关闭/失效的触发排序窗口引用（排序窗口自身负责"双框全空即静默关闭"的判定）。
        /// </summary>
        private void PollOnlineTriggerOrderWindowClosed()
        {
            if (_onlineTriggerOrderWindow == null) return;
            if (!GodotObject.IsInstanceValid(_onlineTriggerOrderWindow) || !_onlineTriggerOrderWindow.Visible)
            {
                _onlineTriggerOrderWindow = null;
                _onlineTriggerOrderCurrentRequest = null;
                _activationSelectionBusy = false;
            }
        }

        /// <summary>【第0回合·调度】本地是否已上报过调度选择（防重复弹出 / 重复上报）。</summary>
        private bool _mulliganReportedLocal;
        /// <summary>【第0回合·调度】当前打开的调度窗（多选选卡窗；快照到达时靠它判"已弹出"）。</summary>
        private CardMultiPickWindow _mulliganWindow;

        // ==================== 【2026-10-20】场上"手牌多选"态（调度 / 手牌上限弃牌 共用） ====================
        // 口径来源：
        //  · 2026-10-19「调度候选＝自己手牌＝全 cat-1 ⇒ 不弹卡面网格窗，改'手牌高亮 + 左键加选/右键取消 + 提示窗确认'」；
        //  · 2026-10-20「恢复步骤手牌上限弃牌也要用这套 UI；但不能不丢，所以不要'一张不丢'的按钮」。
        // 实现要点：
        //  · 状态只存 **UID**（快照重建会整批换掉 `CardUI` 实例，存实例会失效）；
        //  · `_handPickMin/_handPickMax` 决定"确认"何时可用；
        //  · `_handPickAllowCancel=false` ⇒ 不画取消按钮、点标题栏 X 也不生效（强制流程）。
        private bool _handPickActive;

        /// <summary>
        /// 【2026-10-20 修复·"点击手牌提示窗就没了"】本套手牌多选态**是不是开局调度**在用。
        ///
        /// 这套状态机现在有两个用户：①第0回合开局调度；②恢复步骤手牌上限弃牌。
        /// `EnsureMulliganPrompt()` 每次**快照重建后**都会跑一遍，它的收尾分支原本**只看"有没有多选态"、
        /// 不看"是谁在用"** ⇒ 恢复步骤弃牌期间只要有**任何一份快照**到达（服务端下发 / 延迟 1.5s 的
        /// `SnapshotMaxDeferSeconds` 强制应用），弃牌提示窗就会被当成"调度窗"当场关掉，
        /// 玩家看到的就是"提示窗刚出现，点一下手牌（或等一会儿）就没了"。
        /// 故按"用途"打标：只有调度态才允许被 `EnsureMulliganPrompt` 关掉。
        /// </summary>
        private bool _handPickIsMulligan;

        private readonly System.Collections.Generic.List<string> _handPickCandidates = new();
        private readonly System.Collections.Generic.HashSet<string> _handPickPicked = new();
        private int _handPickMin;
        private int _handPickMax;
        private string _handPickHint = "左键选择，右键取消选择";
        private string _handPickTitlePrefix = "已选择";
        private System.Action<System.Collections.Generic.List<string>> _handPickOnConfirm;
        /// <summary>非空 ⇒ "取消"＝真正放弃（回包 Cancelled），而不是调度语义下的"提交空清单"。</summary>
        private System.Action _handPickOnCancel;

        /// <summary>
        /// 【第0回合·调度（客户端驱动）】每次应用快照后检查：若处于第 0 回合且尚未上报，
        /// 就**本地**弹出调度框（不再依赖服务端下发决策请求——那会早于本页挂载而丢失）。
        /// 玩家点"确认调度"时经 `PlayerIntent.MulliganReport` 主动上报，上报那一刻本页必然已就绪。
        ///
        /// 【2026-10-19 用户口径】"游戏开始的调度也要采用选卡类似的 UI"：原来走
        /// `ChoicePromptPanel.BuildMulligan` 的**勾选框列表**（只有卡名、没有卡面），
        /// 现改用 `CardMultiPickWindow`（真卡面网格 + 区域标签 + 点卡切换选中），
        /// 与墓地/手牌/牌库的选卡窗（`CardPickWindow`）同一套观感。回包口径不变：仍是 UID 列表。
        /// </summary>
        private void EnsureMulliganPrompt()
        {
            var turn = _matchClient?.ClientTurnManager;
            if (turn == null) return;
            if (turn.CurrentPhase != global::TurnManager.TurnPhase.Mulligan)   // 仅第0回合
            {
                // 阶段已离开调度（服务端超时结算 / 双方都已确认）⇒ 关掉本地还没确认的调度窗，
                // 否则它会一直挡在战场中央（AllowCancel=false 没有取消出口）。
                if (_mulliganWindow != null && GodotObject.IsInstanceValid(_mulliganWindow))
                {
                    PopupTransition.Close(_mulliganWindow, free: true);
                    _mulliganWindow = null;
                    GD.Print("[ArenaOl] 调度阶段已结束，关闭本地调度窗");
                }
                if (_handPickActive && _handPickIsMulligan) CloseHandPick("调度阶段已结束");
                return;
            }
            if (_mulliganReportedLocal) return;                    // 已上报
            if (_mulliganWindow != null && GodotObject.IsInstanceValid(_mulliganWindow)) return;   // 已弹出
            if (_handPickActive) return;                            // 场上手牌多选态已在进行（调度 / 弃牌）

            // 【Bot 座位不弹调度窗】视角座位由 Bot 驾驶时（双 Bot 观战 / 只开座位1 的配置），
            // 调度由 Bot 自己上报，本地窗口只会有两个后果：挡住观战画面、玩家一确认就和 Bot 抢着上报。
            if (IsBotSeat(_viewSeat)) return;

            int localSeat = _viewSeat;   // 视角座位（= 会话座位）
            var hand = _matchClient.ClientZoneManager?.GetZoneCards(CardZone.Hand, localSeat);
            if (hand == null || hand.Count == 0) return;           // 手牌还没到（等下一份快照）

            // 候选卡面：直接用**本地手牌实例**（此刻手牌已在本机可见，无需服务端下发 refs）
            var cards = new List<CardInstance>();
            foreach (var c in hand)
                if (c != null) cards.Add(c);

            // 【2026-10-19 用户口径·cat-1】调度候选＝自己手牌 ⇒ 全 cat-1 ⇒ **不弹卡面网格窗**，
            // 走"手牌高亮 + 左键加选/右键取消 + 提示窗确认"。只有分类器判成 Window（理论上不会发生，
            // 属于服务端下发隐藏占位等异常）或选目标窗不可用时，才退回原来的 CardMultiPickWindow。
            // 【2026-10-29·收敛执行器】判定与呈现都在 `BeginMulliganFieldPick` 里收口
            // （它自己判形态、判成非手牌多选就返回 false ⇒ 这里退回 CardMultiPickWindow 兜底）。
            if (BeginMulliganFieldPick(localSeat, cards))
                return;

            var req = new CardMultiPickRequest
            {
                Title = "开局调度",
                Hint = "点卡切换选中（先从牌库顶补抽等量张，再把选中的牌放回牌库底并洗牌）；可一张都不选 → 按「确认调度」",
                Cards = cards,
                ChooserId = localSeat,
                PlayerNameOf = SeatName,          // 视角归一：与本页其它窗口同口径
                AreaIndexOf = AreaIndexInView,
                MinCount = 0,                     // 可以不选（＝不调度）
                MaxCount = cards.Count,
                ConfirmLabel = "确认调度",
                AllowCancel = false,              // 开局调度是固定流程，没有取消出口
                OnConfirmed = picked =>
                {
                    _mulliganReportedLocal = true;
                    _mulliganWindow = null;
                    var uids = new System.Collections.Generic.List<string>();
                    if (picked != null)
                        foreach (var inst in picked)
                            if (inst != null && !string.IsNullOrEmpty(inst.UID)) uids.Add(inst.UID);
                    // 客户端驱动：走意图通道上报（服务端按真实手牌权威复检）
                    _matchClient?.SendIntentAs(_actingSeat, Script.Net.PlayerIntent.Kind.MulliganReport, uids.ToArray());
                    GD.Print($"[ArenaOl] 调度已上报：{uids.Count} 张");
                },
            };

            // 低延迟下同一帧可能连发两份快照 ⇒ 先释放旧窗，避免两个窗叠着
            if (_mulliganWindow != null && GodotObject.IsInstanceValid(_mulliganWindow))
            {
                PopupTransition.Close(_mulliganWindow, free: true);
                _mulliganWindow = null;
            }

            var win = new CardMultiPickWindow();
            AddChild(win);            // **先入树、再 Init**（CardUI._Ready 的 SetFace(false) 会盖掉正面）
            try
            {
                win.Init(req);
            }
            catch (System.Exception ex)
            {
                GD.PrintErr($"[ArenaOl] 调度窗构建失败，退回通用决策面板：{ex.Message}");
                PopupTransition.Close(win, free: true);
                OpenMulliganFallbackPrompt(localSeat, hand);
                return;
            }
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现
            _mulliganWindow = win;
            GD.Print($"[ArenaOl] 第0回合·已弹出调度选卡窗（候选 {cards.Count} 张手牌）");
        }

        // ============================================================
        // 【2026-10-20】**场上"手牌多选"通用实现**（开局调度 / 恢复步骤手牌上限弃牌 共用）
        // 候选是自己手牌 ⇒ 全 cat-1 ⇒ 按规则走"场上高亮 + 左键点选"，
        // 多选不能"点一张即提交"，故配一个提示窗承载「确认 / 取消」。
        // 两个使用方的差别只有三处：数量约束（min/max）、有没有取消出口、确认后回什么包。
        // ============================================================

        /// <summary>
        /// 开"场上手牌多选"态。返回 false ⇒ 调用方**必须**退回原来的列表窗/通用面板（不要静默什么都不做）。
        /// </summary>
        /// <param name="cards">候选手牌（只取 UID；快照重建会换掉 CardUI 实例，故不存实例）。</param>
        /// <param name="minCount">"确认"至少需要选中的张数（0＝可以不选）。</param>
        /// <param name="maxCount">最多可选张数（≤0 ⇒ 候选总数）。</param>
        /// <param name="hint">窗内操作提示（左键加选/右键取消 + 本次语义）。</param>
        /// <param name="titlePrefix">窗口标题前半段（后面自动拼"（已选/上限）"）。</param>
        /// <param name="confirmLabel">确认按钮文案。</param>
        /// <param name="cancelLabel">取消按钮文案；`allowCancel:false` 时忽略。</param>
        /// <param name="allowCancel">
        /// 是否给「取消」出口。开局调度＝true（取消即"不调度"）；手牌上限弃牌＝false（用户口径"不能不丢"）。
        /// </param>
        /// <param name="onConfirm">确认回调：按候选顺序输出已选 UID（可空）。</param>
        private bool BeginHandPick(System.Collections.Generic.IReadOnlyList<CardInstance> cards,
            int minCount, int maxCount, string hint, string titlePrefix, string confirmLabel,
            string cancelLabel, bool allowCancel,
            System.Action<System.Collections.Generic.List<string>> onConfirm,
            bool forMulligan = false,
            string windowTitle = null,
            System.Action onCancel = null)
        {
            EnsureTargetWindow();
            if (_onlineTargetWindow == null || cards == null || cards.Count == 0 || onConfirm == null) return false;
            if (_handPickActive) return false;      // 已有另一轮手牌多选在跑（不叠两层状态机）

            _handPickCandidates.Clear();
            foreach (var c in cards)
                if (c != null && !string.IsNullOrEmpty(c.UID)) _handPickCandidates.Add(c.UID);
            if (_handPickCandidates.Count == 0) return false;

            _handPickActive = true;
            _handPickIsMulligan = forMulligan;      // 只有调度态才归 `EnsureMulliganPrompt` 管
            _handPickPicked.Clear();
            _handPickMin = Mathf.Max(0, minCount);
            _handPickMax = maxCount > 0 ? Mathf.Min(maxCount, _handPickCandidates.Count) : _handPickCandidates.Count;
            _handPickHint = string.IsNullOrEmpty(hint) ? "左键选择，右键取消选择" : hint;
            _handPickTitlePrefix = string.IsNullOrEmpty(titlePrefix) ? "已选择" : titlePrefix;
            _handPickOnConfirm = onConfirm;
            _handPickOnCancel = onCancel;   // 非空 ⇒ "取消"＝真正的放弃（回包 Cancelled），不复用调度语义

            _activationSelectionBusy = true;      // 决策期间延后快照应用，避免重建把手牌高亮洗掉
            _activationTargetActive = false;      // 独立状态机：点一张不提交
            _pendingPlayCardUid = null;
            _pendingChoiceTargetRequest = null;

            _onlineTargetWindow.OnTargetPicked = null;
            _onlineTargetWindow.OnExtra = null;
            _onlineTargetWindow.OnMultiConfirmed = SubmitHandPick;
            // 允许取消 ⇒ 取消＝回一个**空清单**（调用方决定语义；调度＝"不调度"）；
            // 给了**显式取消回调**（`onCancel`）时取消＝真正的放弃（回包 Cancelled，例如"从自己手牌选一张弃掉"
            // 的可取消变体）——两种语义不能混，混了就会"点了取消反而提交了当前已选"。
            // ⚠ 2026-11-20 修复：这里原来是 `SubmitHandPick`（＝提交当前已选），正是"点『不调度』
            // 却把选中的牌调度了"的根因；空清单必须走 `SubmitHandPickEmpty`。
            // 强制 ⇒ **没有取消回调**（关窗也被忽略）
            _handPickOnCancel = onCancel;
            _onlineTargetWindow.OnCancelled = allowCancel
                ? (onCancel != null ? (System.Action)CancelHandPick : (System.Action)SubmitHandPickEmpty)
                : null;
            _onlineTargetWindow.SetBlocking(false);
            _onlineTargetWindow.OpenMultiPick(_handPickHint, cancelLabel: cancelLabel,
                showCancel: allowCancel, confirmLabel: confirmLabel,
                windowTitle: !string.IsNullOrEmpty(windowTitle)
                    ? windowTitle
                    : (forMulligan ? "开局调度" : "手牌上限弃牌"));

            RefreshHandPick();
            return true;
        }

        /// <summary>重算手牌高亮：候选＝全部亮起；已选＝`SetPickedHighlight` 另一种强调。</summary>
        private void RefreshHandPick()
        {
            if (!_handPickActive) return;

            _activationLegalCardUids.Clear();
            foreach (var uid in _handPickCandidates) _activationLegalCardUids.Add(uid);

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (ui.Instance.CurrentZone != CardZone.Hand || ui.Instance.OwnerId != _viewSeat) continue;
                bool candidate = _activationLegalCardUids.Contains(ui.Instance.UID);
                ui.SetTargetHighlight(candidate && (_handPickPicked.Count < _handPickMax || _handPickPicked.Contains(ui.Instance.UID)));
                ui.SetPickedHighlight(candidate && _handPickPicked.Contains(ui.Instance.UID));
            }

            // 手牌多选不涉及地区：清掉可能残留的地区高亮/选中，避免与上一局或上一槽串味
            HighlightOnlineCouncilTargets(false);
            ClearOnlineAreaHighlights();
            if (_areaSlots != null)
                foreach (var slot in _areaSlots)
                {
                    if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                    slot.SetSelected(false);
                    slot.SetHighlight(false);
                    slot.OnAreaClicked = null;
                    slot.OnAreaRightClicked = null;
                }

            bool canConfirm = _handPickPicked.Count >= _handPickMin && _handPickPicked.Count <= _handPickMax;
            _onlineTargetWindow?.SetMultiPick(
                _handPickHint,
                $"{_handPickTitlePrefix}（{_handPickPicked.Count}/{_handPickMax}）",
                canConfirm);
        }

        /// <summary>左键＝切换选中；右键＝取消该卡的选中。</summary>
        private void ToggleHandPick(string uid, bool rightClick)
        {
            if (string.IsNullOrEmpty(uid) || !_handPickActive) return;
            if (rightClick)
            {
                if (_handPickPicked.Remove(uid)) RefreshHandPick();
                return;
            }
            if (!_handPickCandidates.Contains(uid)) return;
            if (_handPickPicked.Contains(uid)) _handPickPicked.Remove(uid);
            else if (_handPickPicked.Count < _handPickMax) _handPickPicked.Add(uid);   // 达上限不再加选
            else return;
            RefreshHandPick();
        }

        /// <summary>
        /// 确认：按候选顺序收集已选 UID 交给调用方（窗口与状态一并收掉）。
        /// </summary>
        private void SubmitHandPick() => SubmitHandPickCore(empty: false);

        /// <summary>
        /// 【2026-11-20 修复·"点『不调度』却把选中的牌调度了"】取消出口＝**提交空清单**。
        ///
        /// 事故根因：`BeginHandPick` 里 `allowCancel == true` 且调用方没有给显式 `onCancel` 时，
        /// `OnCancelled` 被接到了 `SubmitHandPick` 上（那条注释写的是"取消＝回一个空清单"，
        /// 但实现是"提交当前已选"）⇒ 玩家选了 3 张再点「不调度（一张不选）」，服务端收到的是那 3 张。
        ///
        /// 语义只有一条：**按钮叫"不调度"就必须交空清单**。所以走同一个收集口、只把"已选集合"换成空集，
        /// 绝不在取消路径上复用"提交"（两条语义混用就是本 bug）。
        /// </summary>
        private void SubmitHandPickEmpty() => SubmitHandPickCore(empty: true);

        /// <summary>提交/放弃的唯一实现。`empty:true` ＝ 放弃选择（空清单，跳过数量约束与已选收集）。</summary>
        private void SubmitHandPickCore(bool empty)
        {
            if (!_handPickActive) return;
            // 强制流程（无取消出口）只能在"选够/选对张数"时提交；按钮本身已禁用，这里再兜一层。
            // 放弃路径不受数量约束（本来就要交 0 张）。
            if (!empty && (_handPickPicked.Count < _handPickMin || _handPickPicked.Count > _handPickMax))
            {
                GD.Print($"[ArenaOl] 手牌多选未达数量约束（{_handPickPicked.Count}/{_handPickMin}..{_handPickMax}），忽略提交");
                return;
            }

            var uids = new System.Collections.Generic.List<string>();
            if (!empty)
            {
                foreach (var uid in _handPickCandidates)
                    if (_handPickPicked.Contains(uid)) uids.Add(uid);
            }

            var cb = _handPickOnConfirm;
            CloseHandPick(empty ? "已放弃选择（提交空清单）" : "已提交");
            cb?.Invoke(uids);
        }

        /// <summary>取消（仅当调用方给了显式取消回调）：不复用"提交"语义，直接交回放弃分支。</summary>
        private void CancelHandPick()
        {
            if (!_handPickActive) return;
            var cb = _handPickOnCancel;
            CloseHandPick("已取消（放弃）");
            cb?.Invoke();
        }

        /// <summary>关闭手牌多选态：清高亮 / 清回调 / 关提示窗 / 复位本地模态。</summary>
        private void CloseHandPick(string why)
        {
            if (!_handPickActive) return;
            _handPickActive = false;
            _handPickIsMulligan = false;
            _handPickOnConfirm = null;
            _handPickOnCancel = null;

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                ui.SetTargetHighlight(false);
                ui.SetPickedHighlight(false);
            }

            _handPickCandidates.Clear();
            _handPickPicked.Clear();
            ClearActivationTargetSelection();      // 清合法集/地区高亮/关窗/复位 _activationSelectionBusy
            if (_onlineTargetWindow != null && GodotObject.IsInstanceValid(_onlineTargetWindow))
            {
                _onlineTargetWindow.OnMultiConfirmed = null;
                _onlineTargetWindow.OnCancelled = null;
            }
            GD.Print($"[ArenaOl] 手牌多选态结束（{why}）");
        }

        /// <summary>
        /// 【2026-10-19 用户口径·cat-1】**开局调度＝场上手牌多选**（不弹卡面网格窗）。
        /// 调度可以"一张都不选"（＝不调度）⇒ 取消出口的语义是"提交空清单"。
        /// 回包仍是 `PlayerIntent.Kind.MulliganReport`（协议零改动）。
        /// </summary>
        private bool BeginMulliganFieldPick(int localSeat, List<CardInstance> cards)
        {
            // 【2026-10-29·收敛执行器】判定交 `Decide`、呈现交 `PresentPick`，这里不再自己拼窗口参数。
            // 调度候选＝自己手牌（恒 cat-1）＋多选 ⇒ `FieldMultiConfirm`；
            // 判成别的说明候选异常（隐藏占位混入等）⇒ **交回调用方兜底**，
            // 绝不能开卡面网格窗（那正是"调度也弹选择框"的老问题）。
            var kind = CardPickChannel.Decide(cards, localSeat, multiSelect: true);
            if (kind != PickPresentation.FieldMultiConfirm) return false;

            bool ok = PresentPick(kind, new PickCall
            {
                Title = "开局调度：已选择",
                Hint = "左键选择要调度的牌，右键取消选择；确认后先补抽等量张，再把选中的牌放回牌库底",
                ChooserId = localSeat,
                Cards = cards ?? new List<CardInstance>(),
                MinCount = 0,
                MaxCount = cards?.Count ?? 0,
                AllowCancel = true,                     // 调度可以"一张都不选"（＝不调度）
                ConfirmLabel = "确认调度",
                CancelLabel = "不调度（一张不选）",
                IsMulligan = true,
                OnMultiConfirmed = uids =>
                {
                    _mulliganReportedLocal = true;     // 先置：避免上报后的快照又弹一次
                    _matchClient?.SendIntentAs(_actingSeat, PlayerIntent.Kind.MulliganReport, uids.ToArray());
                    GD.Print($"[ArenaOl] 调度已上报：{uids.Count} 张（场上手牌多选）");
                },
            });
            if (ok) GD.Print($"[ArenaOl] 第0回合·调度走场上手牌多选（候选 {cards?.Count ?? 0} 张，不弹卡面窗）");
            return ok;
        }

        /// <summary>
        /// 【2026-10-20·用户口径】恢复步骤"手牌上限弃牌"（`Kind.SelectHandCards`，强制恰好 N 张）：
        /// 候选＝本机自己的手牌（全 cat-1）⇒ 与开局调度**同一套**"场上手牌高亮 + 提示窗"，
        /// 不再弹"勾选框列表"。强制流程 ⇒ 没有"一张不丢"的按钮（`allowCancel:false`），
        /// 张数没选够时"确认"是灰的，窗口也关不掉。
        /// 返回 false ⇒ 退回通用决策面板（可放弃的展示类 / 候选不在本机手牌 / 不是"恰好 N 张"）。
        /// </summary>
        /// <summary>
        /// 【2026-10 用户口径·JC119】联机"从**自己手牌**选 N 张"（`Kind.SelectHandCard`）：
        /// 候选全部是"本机自己的手牌"（cat-1）⇒ 按选卡规范用**手牌高亮 + 左键点选 + 提示窗确认**
        /// （不弹卡面网格窗）；可取消的请求（`ForceChoice=false`）给「取消」入口（取消＝放弃该效果）。
        /// 任一候选不是自己手牌（越权/缺失）⇒ 返回 false 交回通用面板，**不猜、不丢候选**。
        /// </summary>
        private bool OpenOnlineSelectHandCardWindow(Script.Net.ChoiceRequest req)
        {
            if (req == null) return false;
            var mgr = _matchClient?.ClientCardManager;
            if (mgr == null) { GD.Print("[ArenaOl] 手牌点选窗跳过：客户端卡管理器未就绪 ⇒ 交回卡面窗"); return false; }
            int chooserId = req.PlayerId > 0 ? req.PlayerId : _viewSeat;
            if (chooserId != _viewSeat)
            {
                // 只能操作本机自己的手牌；答者≠当前视角时，场上根本点不到那些牌。
                GD.Print($"[ArenaOl] 手牌点选窗跳过：答者 P{chooserId} ≠ 当前视角 P{_viewSeat} ⇒ 交回卡面窗");
                return false;
            }

            // 【2026-11-03·用户口径】`NumberMin == 0` 是**合法下限**，不得归一成 1。
            // 出处：DQ006 纽约 / DQ023 巴塞罗那「每位玩家弃掉**任意数量**的手牌，然后抓等量的牌」，
            // 用户明确"0 张合法（弃 0 ⇒ 抓 0）"。旧写法把 0 抬成 1，等于替玩家强制至少弃 1 张，
            // 与卡文/口径相反（且这类请求原本根本进不来——`SelectHandCards` 只尝试弃牌窗）。
            bool allowNone = req.NumberMin <= 0;
            int minCount = allowNone ? 0 : req.NumberMin;
            int maxCount = req.NumberMax > 0 ? req.NumberMax : System.Math.Max(minCount, 1);
            var cards = new List<CardInstance>();
            foreach (var uid in req.OptionUids ?? new List<string>())
            {
                if (string.IsNullOrEmpty(uid)) continue;
                var inst = mgr.GetInstance(uid);
                if (inst == null)
                {
                    // 投影里还查不到 ⇒ 场上没有这张牌的 UI，点选态无从建立（卡面窗有 `RebuildFromRef` 兜底）。
                    GD.Print($"[ArenaOl] 手牌点选窗跳过：候选 {uid} 不在客户端投影（快照未到）⇒ 交回卡面窗");
                    return false;
                }
                cards.Add(inst);
            }
            if (cards.Count < minCount) return false;

            // 【2026-10-30·用户口径 JC034】**弃一张＝点一张即提交**（`FieldSingle`），
            // 不是"点上再点确认"（`FieldMultiConfirm`）——单张还要求确认属于多余一步。
            // 多张（手牌上限弃牌 / 开局调度 / 一次弃 2 张）才走多选 + 确认。
            bool fieldCards = cards.Exists(c => c.CurrentZone != CardZone.Hand);
            bool multi = (fieldCards && allowNone) || maxCount > 1 || minCount > 1;
            var pickKind = CardPickChannel.Decide(cards, chooserId, multi);
            if (pickKind != PickPresentation.FieldSingle && pickKind != PickPresentation.FieldMultiConfirm)
            {
                // 越权/隐藏占位混入 ⇒ 交回通用面板，不猜、不丢候选
                GD.Print($"[ArenaOl] 手牌点选窗跳过：候选被判成 {pickKind}（含 cat-2/隐藏占位）⇒ 交回卡面窗");
                return false;
            }

            // 一次判定 ⇒ **一次**呈现出口（`CardPickChannelTests` 的 1:1 契约）：
            // 单选/多选只是同一个 `PickCall` 上的参数差异，不许拆成两次 `PresentPick` 调用
            //（拆了就等于"判定对了、出口各自二次判断"，正是收敛执行器要消灭的东西）。
            bool single = pickKind == PickPresentation.FieldSingle;
            string location = fieldCards ? "场上高亮的牌" : "自己的手牌";
            bool ok = PresentPick(pickKind, new PickCall
            {
                Title = single
                    ? (string.IsNullOrEmpty(req.Prompt) ? "请选择一张手牌" : req.Prompt)
                    : (fieldCards ? "场上选择：已选择" : "选择手牌：已选择"),
                Hint = single
                    ? "左键点击高亮的手牌即完成选择"
                    : (minCount == maxCount
                        ? $"左键选择 {minCount} 张自己的手牌，右键取消选择"
                        : minCount <= 0
                            ? $"左键选择{location}（最多 {maxCount} 张，可以一张都不选），右键取消选择"
                            : $"左键选择自己的手牌（{minCount}~{maxCount} 张），右键取消选择"),
                WindowTitle = single
                    ? "选择手牌"
                    : (string.IsNullOrEmpty(req.Prompt) ? "选择手牌" : req.Prompt),
                ChooserId = chooserId,
                Cards = cards,
                MinCount = minCount,
                MaxCount = maxCount,
                AllowCancel = !req.ForceChoice,
                ConfirmLabel = "确认",
                IsMulligan = false,
                ChoiceRequest = req,
                // 单选：点一张即提交
                OnSinglePicked = uid =>
                {
                    ClearActivationTargetSelection();
                    _pendingChoiceTargetRequest = null;
                    if (string.IsNullOrEmpty(uid)) return;
                    var res = new Script.Net.ChoiceResult
                    {
                        RequestId = req.RequestId,
                        SelectedUid = uid,
                        Cancelled = false,
                    };
                    // 【2026-11-03】**两种回包形态必须同时满足**：单卡消费者读 `SelectedUid`
                    // （`Kind.SelectHandCard` 的既有全部调用点），列表消费者读 `SelectedUids`
                    // （`Kind.SelectHandCards`：DQ006/DQ023「弃任意数量」在**手牌只有 1 张**时会退化成
                    // `FieldSingle` 单选窗，若只填 `SelectedUid`，服务端读到空列表 ⇒ 玩家明明选了却"弃 0 张"）。
                    res.SelectedUids.Add(uid);
                    ReplyChoice(res);
                    GD.Print($"[ArenaOl] 选择手牌已回包（点选即提交）：{uid}");
                },
                // 取消语义按 `ForceChoice` 区分（可取消 ⇒ 回包 Cancelled；强制 ⇒ 没有取消出口）
                OnCancelled = () =>
                {
                    ClearActivationTargetSelection();
                    _pendingChoiceTargetRequest = null;
                    ReplyChoice(new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = true });
                    GD.Print("[ArenaOl] 选择手牌已取消（回包 Cancelled）");
                },
                // 多选：提示窗确认
                OnMultiConfirmed = picked =>
                {
                    var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    res.SelectedUids.AddRange(picked);
                    // 与单选分支对称：单卡消费者（读 `SelectedUid`）同样拿到"第一张"，
                    // 避免"多选窗选了 1 张，读 `SelectedUid` 的消费者却拿到空串"。
                    res.SelectedUid = picked != null && picked.Count > 0 ? picked[0] : string.Empty;
                    ReplyChoice(res);
                    GD.Print($"[ArenaOl] 选择自己的手牌已回包：{picked.Count} 张");
                },
            });
            if (!ok)
            {
                GD.Print($"[ArenaOl] 手牌点选窗跳过：呈现失败（{pickKind}）⇒ 交回卡面窗");
                return false;
            }
            GD.Print($"[ArenaOl] 选择手牌：{cards.Count} 个候选（{pickKind}）");
            return true;
        }
        private bool OpenOnlineHandLimitDiscardWindow(Script.Net.ChoiceRequest req)
        {
            if (req == null || !req.ForceChoice) return false;
            // 【2026-11-03】只接管**服务端显式声明为"手牌上限弃牌"**的请求。
            // 形状判据（`NumberMin == NumberMax`）不足以区分：DQ029「从手中把一张角色/附属牌放置进场」
            // 同样是 ForceChoice + 恰好 1 张 ⇒ 曾在此被误判成弃牌（用户实测："提示选择要弃掉的牌，
            // 而且牌先被弃掉了"——本窗的 `OnMultiConfirmed` 会走 `TryOptimisticEchoHandLimitDiscard`）。
            if (req.HandCardsPurpose != Script.Net.ChoiceRequest.HandCardsPurposes.HandLimitDiscard) return false;
            if (req.NumberMin <= 0 || req.NumberMin != req.NumberMax) return false;   // 只接管"必须恰好 N 张"
            var mgr = _matchClient?.ClientCardManager;
            if (mgr == null) return false;
            int chooserId = req.PlayerId > 0 ? req.PlayerId : _viewSeat;
            if (chooserId != _viewSeat) return false;      // 只能操作本机自己的手牌

            int required = req.NumberMin;
            var cards = new List<CardInstance>();
            var uids = req.OptionUids ?? new List<string>();
            foreach (var uid in uids)
            {
                if (string.IsNullOrEmpty(uid)) continue;
                var inst = mgr.GetInstance(uid);
                // 候选必须**全部**是"本机自己手牌"：任一缺失/越权 ⇒ 交给旧面板（不猜、不丢候选）
                if (inst == null || inst.CurrentZone != CardZone.Hand || inst.OwnerId != chooserId) return false;
                cards.Add(inst);
            }
            if (cards.Count < required) return false;
            // 【2026-10-29·收敛执行器】判"是不是自己的手牌多选"，其余交回通用面板。
            var pickKind = CardPickChannel.Decide(cards, chooserId, multiSelect: true);
            if (pickKind != PickPresentation.FieldMultiConfirm) return false;

            bool ok = PresentPick(pickKind, new PickCall
            {
                Title = "手牌上限：已选择",
                Hint = $"左键选择要弃掉的牌，右键取消选择；必须恰好弃掉 {required} 张",
                ChooserId = chooserId,
                Cards = cards,
                MinCount = required,
                MaxCount = required,
                AllowCancel = false,
                ConfirmLabel = $"确认弃掉 {required} 张",
                OnMultiConfirmed = picked =>
                {
                    var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    res.SelectedUids.AddRange(picked);
                    // 与通用面板同款：确认瞬间先本地把牌从手牌 UI 摘掉（乐观回显），服务端快照随后收敛
                    TryOptimisticEchoHandLimitDiscard(req, res);
                    ReplyChoice(res);
                    GD.Print($"[ArenaOl] 手牌上限弃牌已回包：{picked.Count}/{required} 张");
                },
            });
            if (ok)
                GD.Print($"[ArenaOl] 手牌上限弃牌走『场上高亮 + 提示窗』（候选 {cards.Count} 张，必须弃 {required} 张）");
            return ok;
        }

        /// <summary>命中点击处的手牌 UI（调度多选用；公共 `PickFieldCardAt` 故意不含手牌）。</summary>
        private CardUI PickHandCardAt(Vector2 globalPos)
        {
            CardUI best = null;
            int bestZ = int.MinValue;
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (ui.Instance.CurrentZone != CardZone.Hand) continue;
                if (ui.Instance.OwnerId != _viewSeat) continue;
                if (!ui.Visible) continue;
                if (!ui.GetVisualGlobalRect().HasPoint(globalPos)) continue;
                if (ui.ZIndex > bestZ || (ui.ZIndex == bestZ && (best == null || ui.GetIndex() > best.GetIndex()))) { bestZ = ui.ZIndex; best = ui; }
            }
            return best;
        }

        /// <summary>调度选卡窗构建失败时的兜底：退回原来的勾选框列表（保证流程不卡死）。</summary>
        private void OpenMulliganFallbackPrompt(int localSeat, List<CardInstance> hand)
        {
            var req = new Script.Net.ChoiceRequest
            {
                PlayerId = localSeat,
                RequestKind = Script.Net.ChoiceRequest.Kind.SelectMulligan,
                Prompt = "开局调度：点选手牌（确认后先从牌库顶补抽等量张，再把选中的牌放回牌库底并洗牌）",
                ForceChoice = false,
                NumberMax = hand.Count,
            };
            foreach (var c in hand)
            {
                if (c == null) continue;
                req.OptionUids.Add(c.UID);
                req.OptionCardRefs.Add(ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
                req.OptionLabels.Add(c.PlayerTemplate?.CardName ?? c.UID);
            }

            if (_choicePromptPanel == null || !GodotObject.IsInstanceValid(_choicePromptPanel))
            {
                _choicePromptPanel = new ChoicePromptPanel();
                AddChild(_choicePromptPanel);
            }
            _choicePromptPanel.Init(req, ResolveChoiceLabel, result =>
            {
                _mulliganReportedLocal = true;
                var picked = (result != null && !result.Cancelled && result.SelectedUids != null)
                    ? result.SelectedUids
                    : new System.Collections.Generic.List<string>();
                _matchClient?.SendIntentAs(_actingSeat, Script.Net.PlayerIntent.Kind.MulliganReport, picked.ToArray());
                GD.Print($"[ArenaOl] 调度已上报（兜底面板）：{picked.Count} 张");
            });
            WindowCenter.PopupCentered(_choicePromptPanel);   // 【2026-10-20·用户口径】弹窗居中唯一实现
        }

        /// <summary>
        /// 【人机对战】该座位是否由 Bot 操作（本地对局 + 房间页勾了「座位2 由电脑操作」）。
        ///
        /// 用途：Bot 座位的决策请求必须**本 UI 完全不碰**——既不开窗、也不切视角。
        /// 不拦的话，本地热座那条"答者 ≠ 视角 ⇒ 自动切到答者"的逻辑会在 Bot 每次决策时
        /// 把玩家的视角拽到座位2，玩家什么都干不了（窗一开就被 Bot 自己答掉，页面上只剩视角乱跳）。
        /// </summary>
        private static bool IsBotSeat(int seat)
        {
            var launcher = LocalMatchLauncher.Instance;
            if (launcher != null && launcher.IsBotSeat(seat)) return true;   // 座位1/座位2 各自独立（人机 / 双 Bot 观战）

            // 【加入 BOT · 2026-11-09】联机房间里房主代叫的那台电脑。
            // 正常路径下它的决策请求不进本 UI（它自己那条 `ClientSession` 订阅），这里是双保险：
            // 万一将来把 BOT 会话也注册进 `_seatClients`，绝不能让玩家替它点决策。
            var onlineBot = Script.Net.Godot.OnlineBotSeat.Instance;
            return onlineBot != null && onlineBot.IsInRoom && onlineBot.Seat == seat;
        }

        /// <summary>收到决策请求后等战场完成表现，再交给原有的窗口分派。</summary>
        private void OnClientChoiceRequest(Script.Net.ChoiceRequest request)
        {
            if (request == null) return;
            if (IsBotSeat(request.PlayerId)) return;   // 人机对战：Bot 座位的问题由 Bot 自己回（见 IsBotSeat）

            if (request.BeforeOpeningHand)
            {
                if (_openingPickRequest != null && _openingPickRequest.RequestId == request.RequestId) return;
                // 起手前检索逐席结算。新的请求到达时，前一席的开局请求已结清。
                ForgetOpeningPick();
                _openingPickRequest = request;
            }
            QueueChoiceForPresentation(request);
        }

        private void QueueChoiceForPresentation(ChoiceRequest request)
        {
            if (!string.IsNullOrEmpty(request.RequestId) && _choicesAwaitingPresentation.Any(
                queued => queued.PlayerId == request.PlayerId && queued.RequestId == request.RequestId)) return;
            _matchSettings?.YieldToMatch();
            CancelPassPrompt();
            _choicesAwaitingPresentation.Enqueue(request);
            WebDiagnostics.Mark("choice.queue", $"id={request.RequestId} count={_choicesAwaitingPresentation.Count}");
        }

        private void ForgetOpeningPick()
        {
            if (_openingPickRequest == null) return;
            var request = _openingPickRequest;
            _openingPickRequest = null;
            _openingPickDraft = Array.Empty<string>();
            for (int left = _choicesAwaitingPresentation.Count; left > 0; --left)
            {
                var queued = _choicesAwaitingPresentation.Dequeue();
                if (queued != request) _choicesAwaitingPresentation.Enqueue(queued);
            }
            if (_choiceSeatByRequestId.ContainsKey(request.RequestId)) SettleChoiceAnswer(request.RequestId, request.PlayerId);
            CloseOpeningPickWindow();
        }

        private void CloseOpeningPickWindow()
        {
            if (_openingPickWindow == null) return;
            if (GodotObject.IsInstanceValid(_openingPickWindow)) _openingPickWindow.CloseSilently();
            if (_onlinePickWindow == _openingPickWindow)
            {
                _onlinePickWindow = null;
                _activationSelectionBusy = false;
            }
            _openingPickWindow = null;
        }

        private bool PrepareChoiceSeat(ChoiceRequest request)
        {
            if (request.PlayerId <= 0 || request.PlayerId == _viewSeat
                || !_seatClients.TryGetValue(request.PlayerId, out var askerClient) || askerClient == null)
                return true;

            // 切换会释放旧窗口，先等待另一席答复。
            if (OtherSeatWithUnansweredChoice(request.PlayerId) > 0) return false;
            int previousSeat = _viewSeat;
            if (!SwitchViewSeat(request.PlayerId)) return false;
            _autoSwitchBackSeat = previousSeat;
            // 下一帧继续消费答者的快照与表现，然后才打开窗口。
            return false;
        }

        private void OpenClientChoiceRequest(ChoiceRequest request)
        {
            WebDiagnostics.Mark("choice.present", $"id={request.RequestId} kind={request.RequestKind}");
            // 【座位归属·2026-10-30 用户口径】窗口必须开在**答者本人**的视角下。
            // 上面已经尽力切了视角；走到这里仍不一致，就只有两种情况：纯联机单连接（正常，服务端只会
            // 问本机这一位）、或安全阀拦住了切换（另一座位还有未回包的决策）。
            // 两者都**不是**"可以拿错人的数据画窗"的理由 ⇒ 只记错误计数，交给判据去卡
            // （`ChoiceWindowContractsTests` 断言本地对局跑完一整轮后该计数必须为 0）。
            if (request.PlayerId > 0 && request.PlayerId != _viewSeat)
            {
                ChoiceSeatMismatchCount++;
                GD.PrintErr($"[ArenaOl·座位归属] ⛔ 决策「{request.RequestKind}」答者 P{request.PlayerId} "
                    + $"≠ 当前视角 P{_viewSeat}：窗里的人不是答者本人（本地热座下即为 BUG）");
            }

            // 【座位三件套】回包座位以服务端指定为准（0 = 未指定 → 退回当前视角）。
            // 本地联机下两条会话的请求都会进到这里（决策事件按座位订阅、不随视角解绑）。
            // 🔴 2026-11-08：**必须按请求登记座位**（`_choiceSeatByRequestId`），不能只写 `_pendingChoiceSeat`：
            //    热座下两包并行时后者会被后到的一包覆盖，先前那包的窗回包就会投错会话（见字段注释）。
            int answerSeat = request.PlayerId > 0 ? request.PlayerId : _viewSeat;
            _pendingChoiceSeat = answerSeat;
            _awaitingAnswerSeat = answerSeat;    // 当前屏幕上该答的那一位；该座位全部请求结清才清 0
            TrackChoiceAnsweredSeat(request);

            // 【诊断·2026-11-12 `--wp-covert`】无人值守自动复现链路：决策请求一律按"无决策者兜底"回包
            // （`ChoiceFallback`：可选→取消，强制→最小合法张数）。不这么做，真人座位每遇一条
            // 「手牌上限弃牌」就要干等 60s 超时，整局被拖成"停在某一步不动"，探针永远等不到自己的
            // 行动阶段（前几轮实测就卡在这里）。**默认关**（`WebPerfParams.CovertProbe` 只在带
            // `--wp-covert` 时为真），真人玩家完全不受影响。
            if (global::WebPerfParams.CovertProbe)
            {
                var fallback = Script.Net.ChoiceFallback.Build(request);
                int picked = fallback.SelectedUids?.Count ?? 0;
                GD.Print($"[COVERT-PROBE] 自动回包 {request.RequestKind} req={request.RequestId}"
                       + $" 取消={(fallback.Cancelled ? "是" : "否")}"
                       + $" 选中={Script.IO.WebSafeText.Int(picked)}");
                ReplyChoice(fallback);
                return;
            }

            // 【对齐单机】决策请求改用单机同款窗口（调查/战斗/破平/支付横置/触发排序/选目标），失败再退回通用决策面板
            if (TryOpenOnlineDecisionWindow(request)) return;

            // 【2026-09 修复·用户实测"JC021 发动、选择地区后，后续目标选择框没有弹出"】
            // 通用决策面板**每次请求都用新实例**：上一个请求完成时面板已 `QueueFree()`，但同一帧内（本地主机/低延迟）
            // 到达的**下一个**请求（多目标逐槽 / 确认面板）会看到"实例仍有效"而复用它 ⇒ 新窗口被随后的释放一起销毁，
            // 表现为"第一个框弹了、后面的框不弹"。这里显式释放旧面板再建新的。
            if (_choicePromptPanel != null && GodotObject.IsInstanceValid(_choicePromptPanel))
                PopupTransition.Close(_choicePromptPanel, free: true);
            _choicePromptPanel = new ChoicePromptPanel();
            AddChild(_choicePromptPanel);
            _choicePromptPanel.Init(request, ResolveChoiceLabel, result =>
            {
                // 【乐观回显·快照架构内】手牌上限弃牌（SelectHandCards 且 NumberMin==NumberMax==N）：
                // 玩家点确认那一刻先在本地把手牌 UI 摘掉、让"弃牌"立即可见，随后由服务端权威快照全量重建收敛。
                // 这是"客户端预测 + 服务端权威"的常规做法：不改变快照驱动架构，只提前呈现"几乎必然成立"的本地结果。
                TryOptimisticEchoHandLimitDiscard(request, result);
                if (_matchClient != null)
                    ReplyChoice(result);
            });
            WindowCenter.PopupCentered(_choicePromptPanel);   // 【2026-10-20·用户口径】弹窗居中唯一实现
        }

        /// <summary>
        /// 【联机·乐观回显】手牌上限弃牌确认瞬间，本地立即把所选卡的手牌 UI 移除（并同步监听到墓地区），
        /// 让"弃牌"在服务端快照回来之前就可见。仅作用于视觉，不写任何 Model；服务端权威快照到达后
        /// <see cref="ApplySnapshot"/> 的全量重建会覆盖本回显，二者最终一致（预测失败也会被纠正）。
        /// 判定口径：<see cref="Script.Net.ChoiceRequest.Kind.SelectHandCards"/> 且 NumberMin==NumberMax（恰好 N 张的强制弃牌）。
        /// </summary>
        private void TryOptimisticEchoHandLimitDiscard(Script.Net.ChoiceRequest request, Script.Net.ChoiceResult result)
        {
            if (request == null || result == null || result.Cancelled) return;
            if (request.RequestKind != Script.Net.ChoiceRequest.Kind.SelectHandCards) return;
            // 【2026-11-03】只有"手牌上限弃牌"才能本地摘手牌：其它用途（如 DQ029 从手牌放置进场）
            // 的牌并没有离开手牌语义，本地摘掉会表现为"牌被弃掉了"。判据＝服务端自报的用途，
            // 不再用形状（`NumberMin==NumberMax`）猜。
            if (request.HandCardsPurpose != Script.Net.ChoiceRequest.HandCardsPurposes.HandLimitDiscard) return;
            if (request.NumberMax <= 0 || request.NumberMin != request.NumberMax) return;   // 仅"恰好 N 张"的强制弃牌
            var selected = result.SelectedUids;
            if (selected == null || selected.Count == 0) return;

            // 仅当这些卡属于本地玩家手牌时才做本地回显（服务端不会让对手弃本方手牌）
            var localHand = HandCtr(_viewSeat);   // 视角归一：本方手牌恒在下方
            if (localHand == null) return;

            int echoed = 0;
            foreach (var uid in selected)
            {
                if (string.IsNullOrEmpty(uid)) continue;
                if (!_cardUIMap.TryGetValue(uid, out var ui) || ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (ui.GetParent() != localHand) continue;   // 不在本方手牌容器内，跳过（避免误摘）
                ui.GetParent()?.RemoveChild(ui);
                _cardUIMap.Remove(uid);
                ui.QueueFree();
                echoed++;
            }
            if (echoed > 0)
            {
                ArrangeHandOnly();
                GD.Print($"[ArenaOl] 乐观回显：手牌上限弃牌 {echoed} 张已本地移除（等待服务端快照收敛）");
            }
        }

        /// <summary>仅重排双方手牌（乐观回显后的即时整理；不触发全量重建）。</summary>
        private void ArrangeHandOnly()
        {
            System.Array.Clear(_handLayout);
            ArrangeChildren(_p1Hand);
            ArrangeChildren(_p2Hand);
        }

        // ==================== 对抗窗口（对齐单机：调查/战斗/破平） ====================

        private PackedScene _strengthWindowScene;        // 联机专用 OnlineStrengthWindow.tscn（不改单机窗口）
        private PackedScene _investigationWindowScene;   // 复用单机 InvestigationWindow.tscn
        private PackedScene _tieBreakWindowScene;        // 复用单机 TieBreakWindow.tscn
        private OnlineStrengthWindow _onlineStrengthWindow;
        /// <summary>【鼠标悬浮预览】整张卡图的悬浮浮层（见 `CardHoverPreview` / `CardPreviewBus`）。</summary>
        private CardHoverPreview _hoverPreview;

        /// <summary>【2026-11-03·DQ011】公开展示提示条（右上角浮动，自动淡出、不吃点击）。</summary>
        private PublicRevealToast _revealToast;
        private MatchHistoryDrawer _historyDrawer;
        private CardUI _historyDragSource;
        private long _publicToastBaseline;
        private bool _hasPublicToastBaseline;

        // ==================== 行动权倒计时（2026-11-05） ====================
        /// <summary>顶部常驻倒计时条（`ActionClockHud` 层）。仅在服务端计时生效时可见。</summary>
        private Control _actionClockBar;
        private Label _actionClockLabel;
        private ProgressBar _actionClockProgress;
        private StyleBoxFlat _actionClockFillNormal;
        private StyleBoxFlat _actionClockFillWarn;
        /// <summary>订阅了时钟的会话（`DetachLauncher` 要按同一引用退订）。</summary>
        private Script.Net.Godot.ClientSession _clockSession;
        /// <summary>最近一次服务端时钟（重连/切视角后重画用）。</summary>
        private Script.Net.ActionClockSnap _lastClock;
        /// <summary>续订"请给我发倒计时"的计时累积（服务端 TTL 6 秒，这里 2 秒续一次）。</summary>
        private double _clockSubAccum;
        private const double ClockSubIntervalSeconds = 2.0;
        /// <summary>已呈现到的展示事件序号（水位）：只呈现比它新的条目，避免重复弹/重连糊一屏。</summary>
        private long _lastRevealSeq;
        private bool _revealBaselineInitialized;
        private InvestigationWindow _onlineInvestigationWindow;
        /// <summary>【6-1·2026-11-08】赢取地区后的「归位顺序」窗（单区横向排序，自建，不复用调查/触发排序窗）。
        /// 每次请求新开一个、回包后自毁 ⇒ 这里只留引用用于收尾清理（切视角/离开战场时 `FreeNode`）。</summary>
        /// <summary>🔴 **按座位**各留一个引用：本地热座下双方的人类请求会**同时**进到这里（两条会话都订阅决策），
        /// 用单个字段会被后一包覆盖 ⇒ 前一个窗仍显示但引用丢了（切视角/离开战场时漏清理，且两个窗叠在一起）。
        /// 纯联机单连接下一次只会收到自己那一包，此表就只有一项。</summary>
        private readonly Dictionary<int, DeckBottomOrderWindow> _deckBottomOrderWindows = new();

        /// <summary>
        /// 【6-1·热座串行·2026-11-08】排队等待的归位顺序请求（`req` + 该包的座位）。
        ///
        /// 🔴 **为什么必须串行**：本地热座下双方两条会话都在本客户端，服务端两包会**同时**到达。
        /// 原实现两包各自开一个 `Window` ⇒ 两个窗**叠在一起**，上面那个挡住下面那个，玩家只能答一个；
        /// 另一个只能等 60s 超时（真机实测表现："没选顺序，它自己按原序回底了"）。
        /// 更糟的是日志里已抓到 `决策「DeckBottomOrder」答者 P2 ≠ 当前视角 P1：窗里的人不是答者本人`——
        /// 第二包到的时候第一包还占着视角，安全阀只拒绝切视角，却仍然把窗开了。
        ///
        /// 所以：**同一时刻只允许一个归位窗**；后到的排队，前一个答完再弹，弹之前把视角让给该座位。
        /// 纯联机（一人一机）下每台只会收到自己那一包，队列恒空，行为不变。
        /// </summary>
        private readonly Queue<(Script.Net.ChoiceRequest Req, int Seat)> _deckBottomOrderQueue = new();
        private PackedScene _deckBottomOrderWindowScene;
        /// <summary>【2026-09·JC062/JC057】联机检视结果窗（与单机 `Arena.PromptInspectCards` 同款）。</summary>
        private InspectWindow _onlineInspectWindow;
        /// <summary>【2026-10-19·选卡方案 5.4】联机"从区域选一张牌"的卡面选择窗（与单机同款）。</summary>
        private CardPickWindow _onlinePickWindow;
        private ChoiceRequest _openingPickRequest;
        private CardPickWindow _openingPickWindow;
        private string[] _openingPickDraft = Array.Empty<string>();
        private bool _onlineCombatWindowOpen;

        /// <summary>
        /// 把服务端下发的决策请求转成**单机同款窗口**：
        ///  - CombatStrength → StrengthWindow（点击场上败方卡左键+1/右键-1，确认后回 ChoiceResult；不本地结算）
        ///  - CombatInvestigation → InvestigationWindow（拖拽把待分配调查卡分到牌库顶/底，确认后回 ChoiceResult）
        ///  - TieBreak → TieBreakWindow（确认/取消→ChoiceResult）
        ///  - PayOrTap → OnlinePayOrTapWindow（对齐单机 Arena.PromptPayOrTap：支付/横置二选一，强制、支付不足置灰）
        ///  - SelectTriggerOrder → OnlineTriggerOrderWindow（对齐单机 TriggerOrderWindow：拖拽排序 + 全部/第一张入堆叠 + 完成）
        ///  - SelectTarget → 场上选目标状态机（对齐单机 TargetSelectionWindow：高亮合法目标，点选完成）
        /// 返回 false 表示未处理（调用方退回通用决策面板）。
        /// </summary>
        private bool TryOpenOnlineDecisionWindow(Script.Net.ChoiceRequest req)
        {
            switch (req.RequestKind)
            {
                case Script.Net.ChoiceRequest.Kind.CombatStrength:
                    return OpenOnlineStrengthWindow(req);
                case Script.Net.ChoiceRequest.Kind.CombatInvestigation:
                    return OpenOnlineInvestigationWindow(req);
                case Script.Net.ChoiceRequest.Kind.Prediction:
                    return OpenOnlinePredictionWindow(req);
                case Script.Net.ChoiceRequest.Kind.DeckBottomOrder:
                    // 【6-1·2026-11-08】赢取地区后的「归位顺序」（单区横向排序，自建窗）。
                    return OpenOnlineDeckBottomOrderWindow(req);
                case Script.Net.ChoiceRequest.Kind.TieBreak:
                    return OpenOnlineTieBreakWindow(req);
                case Script.Net.ChoiceRequest.Kind.PayOrTap:
                    return OpenOnlinePayOrTapWindow(req);
                case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                    return OpenOnlineTriggerOrderWindow(req);
                case Script.Net.ChoiceRequest.Kind.SelectTarget:
                    return OpenOnlineTargetSelectionWindow(req);
                case Script.Net.ChoiceRequest.Kind.SelectActivationCost:
                    // 单卡牺牲按卡牌候选分流，标志代价和多张牺牲使用各自的代价窗。
                    if (req.PickIsSacrifice && OpenSacrificePickViaChannel(req)) return true;
                    return OpenOnlineActivationCostWindow(req);
                case Script.Net.ChoiceRequest.Kind.MultiTargetSlot:
                    // 【2026-09·K15·A86】多目标逐槽：场上看得见的槽走"高亮 + 点击"（与单机同款），
                    // 其余（区域牌堆/玩家槽/无候选）返回 false 退回通用面板的按钮列表。
                    // 【2026-11-01 修复·JC133】"区域牌堆"槽（你的墓地中的角色牌 = cat-2）不能退回通用面板的
                    // 按钮列表（用户口径："JC133 选择墓地角色需要弹出 CAT2"）⇒ 改走**卡面选择窗**
                    // （`CardPickWindow`：真卡面 + 所在区域标签 + 确认/取消），回包格式与逐槽请求一致（`SelectedUid`）。
                    if (OpenOnlineMultiTargetSlotWindow(req)) return true;
                    if (OpenOnlineCardPickWindow(req)) return true;
                    return false;
                case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                case Script.Net.ChoiceRequest.Kind.SelectEffectMode:
                case Script.Net.ChoiceRequest.Kind.NumberInput:
                    // 【K15/K16/K11】确认面板 / 模式分支"选择一项" / 数值输入框：
                    // 走通用决策面板的对应 Build* 分支（ChoicePromptPanel）。
                    return false;
                case Script.Net.ChoiceRequest.Kind.FieldMultiPick:
                    // 【2026-09 用户口径 JC062/JC021】整窗多选（服务端聚合下发）：与单机 1:1 同款
                    // "一个窗 + 场上高亮 + 左键选择/右键取消 + 确认/取消"。
                    // 【2026-10-29·收敛执行器】判定改走统一入口（原来直接开门，绕过了 `Decide`）。
                    return OpenOnlineFieldMultiPickWindowViaPresent(req);
                case Script.Net.ChoiceRequest.Kind.CurbMarks:
                    // 【2026-10-30 用户口径·改版】遏制X：**明细窗**（每地区一行 `[−] n [＋]` + `已分配 n/X`，
                    // 满 X 才能「确认分配」）＋ 场上点选（左键 +1 / 右键 −1）双通道，改同一份状态。
                    // 旧实现只有场上角标 ⇒ 用户实测"点地区完全无反馈"（点不中就毫无提示，且选目标窗不可用时整段不执行）。
                    return OpenOnlineCurbMarksWindow(req);
                case Script.Net.ChoiceRequest.Kind.AreaAllocation:
                    // 【NP79·2026-11-21】按地区分配一个总量（CQ014②「在至多三个目标地区上生成至多三个…」）：
                    // 与遏制**同一个窗形与同一份状态机**（`OpenOnlineAreaAllocationWindow`），
                    // 差别只在语义"至多 N 个、至少 M 个"（`AmountIsMax`/`AmountMin`）与窗面文案（服务端给）。
                    return OpenOnlineAreaAllocationWindow(req);
                case Script.Net.ChoiceRequest.Kind.InspectCards:
                    // 【2026-09·JC062/JC057 用户口径】检视结果：与单机 1:1 同款 `InspectWindow`
                    // （整批卡面列在一个窗、只有一个『确认』）；请求未带卡面引用时退回通用面板（卡名列示）。
                    return OpenOnlineInspectWindow(req);
                case Script.Net.ChoiceRequest.Kind.SelectHandCards:
                    // 【2026-11-03·用户口径】"选自己的手牌"按**用途**分流，而不是按形状猜：
                    //  · 用途＝手牌上限弃牌（`HandCardsPurpose == 1`）⇒ 专用窗（强制恰好 N 张、弃牌文案、乐观回显）；
                    //  · 其余（DQ006/DQ023「弃任意数量」、DQ029「选一张放置」、JC081 展示…）⇒ 通用 CAT1 窗
                    //    （场上手牌高亮 + 提示窗，标题/提示一律取服务端 `Prompt`）。
                    // 旧实现只尝试弃牌窗、失败就退回**勾选框列表面板**，用户实测 DQ006/DQ023
                    // "弹出了错误选择窗（这里属于 CAT1）"；而 DQ029 因为形状恰好等于"强制恰好 1 张"
                    // 被误判成弃牌窗 ⇒ "提示选择要弃掉的牌，牌还先被弃掉了"。
                    if (OpenOnlineHandLimitDiscardWindow(req)) return true;
                    if (OpenOnlineSelectHandCardWindow(req)) return true;
                    return false;
                case Script.Net.ChoiceRequest.Kind.SelectHandCard:
                    // 【2026-10-30·用户口径 JC034】**从自己的手牌里选牌**（弃牌 / 封印 / 选一张打出）
                    // 一律走「场上手牌高亮」：单张＝点一张即提交，多张＝高亮多选 + 确认。
                    // 候选不是本机自己的手牌（典型：JC114「由施术者从对手手牌中指定」）⇒ 交给下面的
                    // 卡面网格窗（那些牌不在你的场上，点不到，只能列出来挑）。
                    if (OpenOnlineSelectHandCardWindow(req)) return true;
                    return OpenOnlineCardPickWindow(req);
                case Script.Net.ChoiceRequest.Kind.SelectZoneCard:
                case Script.Net.ChoiceRequest.Kind.SelectDeckCard:
                    // 【2026-10-19·选卡方案 5.4】**从区域选一张牌**（墓地/牌库）：
                    // 与单机 1:1 同款 `CardPickWindow`（真卡面 + 所在区域标签 + 确认/取消），
                    // 取代通用决策面板的一列按钮；未带卡面引用时退回通用面板。
                    return OpenOnlineCardPickWindow(req);
                default:
                    return false;
            }
        }

        private T LoadWindowScene<T>(ref PackedScene cache, string path) where T : Node
        {
            if (cache == null) cache = ResourceLoader.Load<PackedScene>(path);
            return cache?.Instantiate<T>();
        }

        /// <summary>
        /// 【P2·联机】激活**代价选择窗**（与单机三套窗 1:1）：
        ///  · **固定/单张模式**（`Amount > 0` 或牺牲代价）：一张卡一个按钮（文案由服务端组装：
        ///    "牺牲 X" / "从 X 上移除 N 个标志"）＋"取消（不发动）" → 回包 `SelectedUid`；
        ///  · **逐卡分配模式**（`Amount <= 0`，JC055②"移除 X 个标志、X 由玩家选、至少 1"）：
        ///    **复刻单机 `ShowCounterAllocationStep`** —— 点一次某张卡即记录 1 点（显示"已选 X / 共 N"），
        ///    满额后该卡不可再加，"确认（共移除 N 个）"仅在总量 ≥ 1 时出现，另有"重置选择"与"取消（不发动）"
        ///    → 回包 `SelectedUids` + `SelectedAmounts`（与单机 `allocation` 字典同义）。
        /// 候选与上限**全部由服务端下发**（`OptionUids`/`OptionLabels`/`OptionMaxAmounts`/`Amount`），
        /// 客户端只收集、不重算规则。
        /// </summary>
        /// <summary>
        /// **单卡牺牲代价**的候选呈现走统一分流
        /// （`CardPickChannel.Decide` ⇒ `PresentPick`）。
        ///
        /// 为什么：牺牲候选是**卡**，玩家需要看到卡面、点场上那张卡；旧实现只给一行行
        /// "牺牲 XXX" 的文字按钮，与"选卡找卡 UI"的 CAT1/CAT2 口径完全脱节（用户实测 JZ021）。
        ///
        /// 分流口径（与其它取目标入口同源，不在本方法里另判）：
        ///  · 候选**全部** cat-1（争夺区角色/暗藏者、结附于地区的附属…）⇒ `FieldSingle`：场上高亮 + 点一张即提交；
        ///  · 混入任何 cat-2（资产区、结附于卡的附属、对手手牌…）⇒ `CardGridWindow`：卡面网格窗。
        ///
        /// 回包与旧窗**逐字一致**（`SelectedUid` / `Cancelled`）⇒ 服务端的权威复检与原子收尾完全不需要改。
        /// 解析不出候选时返回 false，交回旧窗兜底（不静默吞掉选择）。
        /// </summary>
        private bool OpenSacrificePickViaChannel(Script.Net.ChoiceRequest req)
        {
            var mgr = _matchClient?.ClientCardManager;
            if (req == null || mgr == null) return false;

            var byUid = new Dictionary<string, Script.Net.ZoneCardRef>();
            if (req.OptionCardRefs != null)
                foreach (var r in req.OptionCardRefs)
                    if (r != null && !string.IsNullOrEmpty(r.Uid)) byUid[r.Uid] = r;

            var cards = new List<CardInstance>();
            foreach (var uid in req.OptionUids ?? new List<string>())
            {
                if (string.IsNullOrEmpty(uid)) continue;
                if (byUid.TryGetValue(uid, out var r))
                {
                    var built = mgr.RebuildFromRef(r);
                    if (built != null) { cards.Add(built); continue; }
                }
                var local = mgr.GetInstance(uid);
                if (local != null) cards.Add(local);
            }
            if (cards.Count == 0)
            {
                GD.PrintErr("[ArenaOl] 牺牲候选窗：客户端没有任何可解析的候选实例 → 退回代价按钮窗");
                return false;
            }

            int chooserId = req.PlayerId > 0 ? req.PlayerId : _viewSeat;
            var kind = CardPickChannel.Decide(cards, chooserId, multiSelect: false);

            // 【JZ021·2026-11-28】两个出口都收干净再回包：旧实现只复位 busy/active 两个标志，
            // **场上的目标高亮与地区高亮留在原处**（实测：取消后窗关了、卡还亮着 ⇒ 玩家以为还能点）。
            // 统一走 `ClearActivationTargetSelection`（场上高亮／秘社高亮／地区高亮／待定目标一并清）。
            void ReplySelected(string uid)
            {
                ClearActivationTargetSelection();
                ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = req.RequestId,
                    Cancelled = false,
                    SelectedUid = uid ?? "",
                });
                GD.Print($"[ArenaOl] 牺牲代价已回包（{kind}）：{uid}");
            }

            void ReplyCancelled()
            {
                ClearActivationTargetSelection();
                ReplyChoice(new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = true });
                GD.Print("[ArenaOl] 牺牲代价取消（不发动）→ 回包 Cancelled");
            }

            var prompt = string.IsNullOrEmpty(req.Prompt) ? "选择要牺牲的卡" : req.Prompt;
            return PresentPick(kind, new PickCall
            {
                Title = prompt,
                Hint = $"{prompt}（取消＝不发动）",
                ChooserId = chooserId,
                Cards = cards,
                CardUids = new List<string>(req.OptionUids ?? new List<string>()),
                AllowCancel = true,
                CancelLabel = "取消（不发动）",
                ChoiceRequest = req,
                OnSinglePicked = ReplySelected,
                OnCancelled = ReplyCancelled,
            });
        }

        private bool OpenOnlineActivationCostWindow(Script.Net.ChoiceRequest req)
        {
            if (req.IsTimeMarkerCost && OpenTimeMarkerCost(req)) return true;
            var uids = req.OptionUids ?? new List<string>();
            var labels = req.OptionLabels ?? new List<string>();
            var maxes = req.OptionMaxAmounts ?? new List<int>();
            // **逐卡分配模式**的判据＝服务端下发了"每张卡的现有标志数上限"（`OptionMaxAmounts` 非空）；
            // 其余（牺牲代价 / 固定数量标志代价）＝**单张模式**（一张卡一个按钮）。
            bool allocationMode = maxes.Count > 0;

            if (allocationMode)
            {
                var allocation = new Dictionary<string, int>();
                // 取消/关窗 → 回包 Cancelled（否则服务端要等超时）；同时复位本地模态
                System.Action cancel = () =>
                {
                    _activationSelectionBusy = false;
                    ReplyChoice(
                        new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = true });
                };
                System.Action reopen = null;
                reopen = () =>
                {
                    int total = 0;
                    foreach (var kv in allocation) total += kv.Value;
                    var items = new List<ActivationChoiceItem>();
                    for (int i = 0; i < uids.Count; i++)
                    {
                        string uid = uids[i];
                        int have = (i < maxes.Count) ? maxes[i] : 0;
                        allocation.TryGetValue(uid, out int used);
                        string name = (i < labels.Count && !string.IsNullOrEmpty(labels[i])) ? labels[i] : uid;
                        bool full = used >= have || req.NumberMax > 0 && total >= req.NumberMax;
                        string capturedUid = uid;
                        items.Add(new ActivationChoiceItem
                        {
                            Label = $"{name}：移除 1 个（已选 {used} / 共 {have}）",
                            Disabled = full,
                            OnChosen = () =>
                            {
                                if (!full) allocation[capturedUid] = used + 1;
                                reopen();
                            },
                        });
                    }
                    if (total >= Math.Max(req.NumberMin, req.Amount))
                    {
                        items.Add(new ActivationChoiceItem
                        {
                            Label = $"确认（共移除 {total} 个标志）",
                            OnChosen = () =>
                            {
                                var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                                foreach (var kv in allocation)
                                {
                                    if (string.IsNullOrEmpty(kv.Key) || kv.Value <= 0) continue;
                                    res.SelectedUids.Add(kv.Key);
                                    res.SelectedAmounts.Add(kv.Value);
                                }
                                _activationSelectionBusy = false;
                                ReplyChoice(res);
                                GD.Print($"[ArenaOl] 激活标志代价已回包：{res.SelectedUids.Count} 张卡、共 {total} 个标志");
                            },
                        });
                    }
                    else
                    {
                        items.Add(new ActivationChoiceItem
                        {
                            Label = req.NumberMax > 0 ? $"（请选择恰好 {req.NumberMax} 个标志）" : "（请至少选择 1 个标志才能确认）",
                            Disabled = true,
                            OnChosen = () => { },
                        });
                    }
                    if (total > 0) items.Add(new ActivationChoiceItem
                    {
                        Label = "重置选择",
                        OnChosen = () => { allocation.Clear(); reopen(); },
                    });
                    items.Add(new ActivationChoiceItem { Label = "取消（不发动）", OnChosen = cancel });
                    OpenOnlineChoiceWindow(items, cancel);
                };
                reopen();
                GD.Print($"[ArenaOl] 激活标志代价窗（逐卡分配）：候选 {uids.Count} 张");
                return true;
            }

            // 【NP48】多选模式（恰好 N 张，每张最多选一次）：`Amount > 1` 且非逐卡分配。
            // 为什么独立一支而不是改单张模式：单张模式点一张即回包（`SelectedUid`），
            // 多选要"攒够 N 张再确认"（`SelectedUids`）——回包形状与交互都不同。
            bool multiPickMode = !allocationMode && req.Amount > 1;

            if (multiPickMode)
            {
                int need = req.Amount;
                var chosen = new List<string>();
                System.Action cancelMulti = () =>
                {
                    _activationSelectionBusy = false;
                    ReplyChoice(new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = true });
                };
                System.Action rebuild = null;
                rebuild = () =>
                {
                    var items = new List<ActivationChoiceItem>();
                    for (int i = 0; i < uids.Count; i++)
                    {
                        string uid = uids[i];
                        if (string.IsNullOrEmpty(uid)) continue;
                        string name = (i < labels.Count && !string.IsNullOrEmpty(labels[i])) ? labels[i] : uid;
                        bool pickedAlready = chosen.Contains(uid);
                        string capturedUid = uid;
                        items.Add(new ActivationChoiceItem
                        {
                            Label = $"{(pickedAlready ? "✔ " : "")}{name}（已选 {chosen.Count} / 共 {need}）",
                            Disabled = pickedAlready,
                            OnChosen = () =>
                            {
                                if (!pickedAlready && chosen.Count < need) chosen.Add(capturedUid);
                                rebuild();
                            },
                        });
                    }
                    if (chosen.Count >= need)
                    {
                        items.Add(new ActivationChoiceItem
                        {
                            Label = $"确认（已选 {chosen.Count} 张）",
                            OnChosen = () =>
                            {
                                var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                                foreach (var uid in chosen) res.SelectedUids.Add(uid);
                                _activationSelectionBusy = false;
                                ReplyChoice(res);
                                GD.Print($"[ArenaOl] 激活代价多选已回包：{chosen.Count} 张");
                            },
                        });
                        items.Add(new ActivationChoiceItem
                        {
                            Label = "重置选择",
                            OnChosen = () => { chosen.Clear(); rebuild(); },
                        });
                    }
                    else
                    {
                        items.Add(new ActivationChoiceItem
                        {
                            Label = $"（还需选择 {need - chosen.Count} 张才能确认）",
                            Disabled = true,
                            OnChosen = () => { },
                        });
                    }
                    items.Add(new ActivationChoiceItem { Label = "取消（不发动）", OnChosen = cancelMulti });
                    OpenOnlineChoiceWindow(items, cancelMulti);
                };
                rebuild();
                GD.Print($"[ArenaOl] 激活代价窗（多选 {need} 张）：候选 {uids.Count} 张");
                return true;
            }

            // 固定/单张模式：一张卡一个按钮（文案由服务端给出）
            System.Action cancelSingle = () =>
            {
                _activationSelectionBusy = false;
                ReplyChoice(
                    new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = true });
            };
            var single = new List<ActivationChoiceItem>();
            for (int i = 0; i < uids.Count; i++)
            {
                string uid = uids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                string label = (i < labels.Count && !string.IsNullOrEmpty(labels[i])) ? labels[i] : uid;
                string capturedUid = uid;
                single.Add(new ActivationChoiceItem
                {
                    Label = label,
                    OnChosen = () =>
                    {
                        _activationSelectionBusy = false;
                        ReplyChoice(new Script.Net.ChoiceResult
                        {
                            RequestId = req.RequestId,
                            Cancelled = false,
                            SelectedUid = capturedUid,
                        });
                    },
                });
            }
            single.Add(new ActivationChoiceItem { Label = "取消（不发动）", OnChosen = cancelSingle });
            OpenOnlineChoiceWindow(single, cancelSingle);
            GD.Print($"[ArenaOl] 激活代价窗（单选）：候选 {uids.Count} 张");
            return true;
        }

        /// <summary>战斗对抗：使用**联机专用** `OnlineStrengthWindow`（与单机视觉/操作一致，但不本地结算）；
        /// 合法承伤目标由服务端下发的 `OptionUids` 决定（客户端不复制规则）。</summary>
        private bool OpenOnlineStrengthWindow(Script.Net.ChoiceRequest req)
        {
            var win = LoadWindowScene<OnlineStrengthWindow>(ref _strengthWindowScene, "res://Scenes/Net/OnlineStrengthWindow.tscn");
            if (win == null) return false;

            var legal = new HashSet<string>(req.OptionUids ?? new List<string>());
            AddChild(win);
            win.IsLegalTarget = inst => inst != null && legal.Contains(inst.UID);   // 服务端下发的合法目标集合
            win.FindCardUI = FindCardUiByUid;                                        // 显示/清除分配数字
            win.OnConfirmed = (damageAlloc, traumaAlloc) =>
            {
                var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                // 【LC·创伤 N】伤害与创伤是**两笔并列**：同一张卡可能只分到创伤（伤害 0）或只分到伤害。
                // 故先取两套字典的**键并集**（保持先伤害后创伤的出现顺序），再逐卡把两个数值列补齐
                // —— 两个 List 必须与 SelectedUids **同序等长**，服务端按索引一一读取。
                var order = new List<CardInstance>();
                if (damageAlloc != null)
                    foreach (var kv in damageAlloc)
                        if (kv.Key != null && kv.Value > 0 && !order.Contains(kv.Key)) order.Add(kv.Key);
                if (traumaAlloc != null)
                    foreach (var kv in traumaAlloc)
                        if (kv.Key != null && kv.Value > 0 && !order.Contains(kv.Key)) order.Add(kv.Key);
                foreach (var card in order)
                {
                    res.SelectedUids.Add(card.UID);
                    res.SelectedAmounts.Add(damageAlloc != null && damageAlloc.TryGetValue(card, out int d) ? d : 0);
                    res.SelectedTraumaAmounts.Add(traumaAlloc != null && traumaAlloc.TryGetValue(card, out int t) ? t : 0);
                }
                ReplyChoice(res);
                _onlineStrengthWindow = null;
                _onlineCombatWindowOpen = false;
                _activationSelectionBusy = false;
                GD.Print($"[ArenaOl] 战斗对抗分配已回包：{res.SelectedUids.Count} 个目标" +
                         $"（伤害合计 {SumOfAmounts(res.SelectedAmounts)}，创伤合计 {SumOfAmounts(res.SelectedTraumaAmounts)}）");
            };
            // 【LC·创伤 N】把服务端算好的"可转换创伤上限"交给窗口（0 ⇒ 不出现创伤控件，旧版行为）
            win.Configure(req.PlayerId, req.Amount, req.AreaUid, req.AreaNo, req.TraumaCapacity);
            // 【LC·护卫 N·2026-11-07】把与 OptionUids 同序的护卫需求交给窗口（空/全 0 ⇒ 无约束）
            win.SetGuardNeeds(req.OptionUids, req.GuardAmounts);
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现

            _onlineStrengthWindow = win;
            _onlineCombatWindowOpen = true;
            _activationSelectionBusy = true;   // 决策期间本地模态（并延后快照应用，避免重建打断窗口）
            GD.Print($"[ArenaOl] 战斗对抗窗口已打开（地区{req.AreaNo}，伤害 {req.Amount}，" +
                     $"创伤上限 {req.TraumaCapacity}，护卫目标 {CountPositive(req.GuardAmounts)}，合法目标 {legal.Count}）");
            return true;
        }

        /// <summary>【LC·创伤 N】把并行的数值列求和（仅用于日志，不参与任何规则判定）。</summary>
        private static int SumOfAmounts(System.Collections.Generic.List<int> amounts)
        {
            if (amounts == null) return 0;
            int s = 0;
            foreach (var v in amounts) s += v;
            return s;
        }

        /// <summary>【LC·护卫 N】数一列里有多少个 &gt; 0 的条目（仅用于日志，不参与任何规则判定）。</summary>
        private static int CountPositive(System.Collections.Generic.List<int> amounts)
        {
            if (amounts == null) return 0;
            int n = 0;
            foreach (var v in amounts) if (v > 0) n++;
            return n;
        }

        /// <summary>调查对抗：复用单机 InvestigationWindow；待分配卡由快照（仅决策者可见）投影提供。</summary>
        private bool OpenOnlineInvestigationWindow(Script.Net.ChoiceRequest req)
        {
            var win = LoadWindowScene<InvestigationWindow>(ref _investigationWindowScene, "res://Scenes/CombatResolution/InvestigationWindow.tscn");
            if (win == null) return false;

            var cards = new List<CardInstance>();
            // 【关键】决策等待期间服务端不会推快照 → 待分配卡必须随请求下发（OptionCardRefs）；
            // 客户端用投影 CardManager 按引用重建实例（含模板，可显示卡面）。
            var clientCardMgr = _matchClient?.ClientCardManager;
            if (clientCardMgr != null && req.OptionCardRefs != null)
            {
                foreach (var r in req.OptionCardRefs)
                {
                    if (r == null) continue;
                    var inst = clientCardMgr.RebuildFromRef(r);
                    if (inst != null) cards.Add(inst);
                }
            }
            // 兜底：若请求未带引用（旧服务端），退回用快照投影的待分配卡
            if (cards.Count == 0)
            {
                var projected = _matchClient?.ClientInvestigationCards;
                if (projected != null) foreach (var c in projected) if (c != null) cards.Add(c);
            }
            if (cards.Count == 0)
            {
                GD.PrintErr("[ArenaOl] 调查对抗窗口：未拿到待分配卡（请求缺 OptionCardRefs 且快照无投影），退回通用决策面板");
                PopupTransition.Close(win, free: true);
                return false;
            }

            AddChild(win);
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现
            win.OnResolved = () => { _onlineInvestigationWindow = null; _onlineCombatWindowOpen = false; _activationSelectionBusy = false; };
            win.Configure(req.PlayerId, req.AreaNo, cards,
                (winner, toTop, toBottom) =>
                {
                    // 回包语义：SelectedUids = 放回牌库顶的顺序（未选中的由服务端放牌库底）
                    var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    if (toTop != null) foreach (var c in toTop) if (c != null) res.SelectedUids.Add(c.UID);
                    // 【2026-10】底框顺序也要回传（此前只回顶框 ⇒ 服务端按原牌序置底、玩家在底框内排的顺序被丢弃）
                    if (toBottom != null) foreach (var c in toBottom) if (c != null) res.BottomUids.Add(c.UID);
                    ReplyChoice(res);
                    _onlineInvestigationWindow = null;
                    _onlineCombatWindowOpen = false;
                    _activationSelectionBusy = false;
                    GD.Print($"[ArenaOl] 调查对抗放回已回包：牌库顶 {res.SelectedUids.Count} 张");
                },
                (pid, count) => { /* 联机：抽牌由服务端结算，客户端不执行 */ });

            _onlineInvestigationWindow = win;
            _onlineCombatWindowOpen = true;
            _activationSelectionBusy = true;
            GD.Print($"[ArenaOl] 调查对抗窗口已打开（地区{req.AreaNo}，待分配 {cards.Count} 张）");
            return true;
        }

        /// <summary>
        /// 【P4·预测X】复用单机调查对抗分配窗口（`InvestigationWindow`）：把牌库顶 X 张拖到"牌库顶/牌库底"两区。
        /// 与调查对抗的唯一差别：标题为"预测X"、**不抽牌**。
        /// 待分配的 X 张必须随请求下发（`OptionCardRefs`，决策等待期间服务端不推快照），否则退回通用决策面板。
        /// 回包语义与调查对抗一致：`SelectedUids` = 置于牌库顶的牌（有序），其余按原序置底（服务端权威结算）。
        /// </summary>
        private bool OpenOnlinePredictionWindow(Script.Net.ChoiceRequest req)
        {
            var win = LoadWindowScene<InvestigationWindow>(ref _investigationWindowScene, "res://Scenes/CombatResolution/InvestigationWindow.tscn");
            if (win == null) return false;

            var cards = new List<CardInstance>();
            var clientCardMgr = _matchClient?.ClientCardManager;
            if (clientCardMgr != null && req.OptionCardRefs != null)
            {
                foreach (var r in req.OptionCardRefs)
                {
                    if (r == null) continue;
                    var inst = clientCardMgr.RebuildFromRef(r);
                    if (inst != null) cards.Add(inst);
                }
            }
            if (cards.Count == 0)
            {
                GD.PrintErr("[ArenaOl] 预测窗口：未拿到待分配牌（请求缺 OptionCardRefs），退回通用决策面板");
                PopupTransition.Close(win, free: true);
                return false;
            }

            AddChild(win);
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现
            win.OnResolved = () => { _onlineInvestigationWindow = null; _onlineCombatWindowOpen = false; _activationSelectionBusy = false; };
            win.Configure(req.PlayerId, 0, cards,
                (pid, toTop, toBottom) =>
                {
                    var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                    if (toTop != null) foreach (var c in toTop) if (c != null) res.SelectedUids.Add(c.UID);
                    // 【2026-10】底框顺序也要回传（此前只回顶框 ⇒ 服务端按原牌序置底、玩家在底框内排的顺序被丢弃）
                    if (toBottom != null) foreach (var c in toBottom) if (c != null) res.BottomUids.Add(c.UID);
                    ReplyChoice(res);
                    _onlineInvestigationWindow = null;
                    _onlineCombatWindowOpen = false;
                    _activationSelectionBusy = false;
                    GD.Print($"[ArenaOl] 预测置顶已回包：牌库顶 {res.SelectedUids.Count} 张");
                },
                (pid, count) => { /* 预测不是抽牌：联机同样不抽牌 */ },
                // 【2026-10 用户口径·JC104】与单机同一份文案（预测动作 UI：窗口标题栏 + 标题 + 两区 + 提示）
                Script.UI.AllocationWindowTexts.Prediction(cards.Count));

            _onlineInvestigationWindow = win;
            _onlineCombatWindowOpen = true;
            _activationSelectionBusy = true;
            GD.Print($"[ArenaOl] 预测窗口已打开（待分配 {cards.Count} 张）");
            return true;
        }

        /// <summary>
        /// 【6-1·2026-11-08】「归位顺序」窗：赢取地区后，双方各自把**自己**区内的卡排成"回牌库底的先后"。
        ///
        /// 与预测窗（`OpenOnlinePredictionWindow`）的差别，也是**不复用它**的理由：
        ///  · 只有**一个区**——归位没有"顶/底"两个去向，全部回库底，只需决定先后；
        ///  · 候选＝服务端按座位下发的**本玩家自己的卡**（对手的卡一张都不会到客户端）；
        ///  · 回包只认 `SelectedUids`（有序），不用 `BottomUids`。
        /// 用户 2026-11-08 口径："不要修改以前的排序窗，如果无法复用就做个新的" ⇒ 走新窗
        /// `DeckBottomOrderWindow`，`InvestigationWindow` / `TriggerOrderRoot` 一个字节都不动。
        ///
        /// 请求缺 `OptionCardRefs`（旧服务端/异常）⇒ 返回 false 退回通用决策面板，**不静默丢这次选择**。
        /// </summary>
        private bool OpenOnlineDeckBottomOrderWindow(Script.Net.ChoiceRequest req)
        {
            int seat = req.PlayerId > 0 ? req.PlayerId : _viewSeat;

            // 🔴 【6-1·热座串行】已有窗在等玩家作答（另一座位那包先到）⇒ 排队，等它答完再弹。
            //    不能照旧直接开：两个 `Window` 会叠在一起，上面那个挡住下面那个 ⇒ 玩家只答一个、
            //    另一个被漏掉（以前靠 60s 超时兜底才继续，真机看到的就是"没选就自动按原序回底"）。
            if (HasLiveDeckBottomOrderWindow())
            {
                _deckBottomOrderQueue.Enqueue((req, seat));
                GD.Print($"[6-1] 归位顺序请求（座位 P{seat}）排队：当前已有窗在等作答（避免两窗相叠漏答）");
                return true;
            }
            return ShowDeckBottomOrderWindow(req, seat);
        }

        /// <summary>当前是否有**活着**的归位顺序窗（顺手剔除已销毁的引用）。</summary>
        private bool HasLiveDeckBottomOrderWindow()
        {
            if (_deckBottomOrderWindows.Count == 0) return false;
            var dead = new List<int>();
            foreach (var kv in _deckBottomOrderWindows)
                if (kv.Value == null || !GodotObject.IsInstanceValid(kv.Value)) dead.Add(kv.Key);
            foreach (int k in dead) _deckBottomOrderWindows.Remove(k);
            return _deckBottomOrderWindows.Count > 0;
        }

        /// <summary>
        /// 【6-1·热座串行】前一个归位窗答完后，把队里下一个弹出来（弹之前把视角让给该座位）。
        /// 用 `CallDeferred` 排在回包与"还视角"之后执行，否则会以错误一方的视角开窗。
        /// </summary>
        private void FlushDeckBottomOrderQueue()
        {
            while (_deckBottomOrderQueue.Count > 0)
            {
                var (nextReq, nextSeat) = _deckBottomOrderQueue.Peek();
                if (nextReq == null) { _deckBottomOrderQueue.Dequeue(); continue; }
                if (HasLiveDeckBottomOrderWindow()) return;      // 还有窗在等，等它答完再继续

                _deckBottomOrderQueue.Dequeue();
                if (nextSeat != _viewSeat) SwitchViewSeat(nextSeat);   // 热座：让画面属于答者
                if (ShowDeckBottomOrderWindow(nextReq, nextSeat)) return;   // 一次只开一个
            }
        }

        /// <summary>真正开窗（调用前须保证当前没有活跃窗）。</summary>
        private bool ShowDeckBottomOrderWindow(Script.Net.ChoiceRequest req, int seat)
        {
            var cards = new List<CardInstance>();
            var clientCardMgr = _matchClient?.ClientCardManager;
            if (clientCardMgr != null && req.OptionCardRefs != null)
            {
                foreach (var r in req.OptionCardRefs)
                {
                    if (r == null) continue;
                    var inst = clientCardMgr.RebuildFromRef(r);
                    if (inst != null) cards.Add(inst);
                }
            }
            if (cards.Count < 2)
            {
                // 0/1 张没有"排序"可言：服务端本不该问。走到这里按原序回包，不弹空窗白等。
                var res0 = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                if (req.OptionUids != null) foreach (var u in req.OptionUids) res0.SelectedUids.Add(u);
                ReplyChoice(res0);
                GD.Print($"[6-1] 归位顺序：候选 {cards.Count} 张（<2）⇒ 按原序直接回包");
                return true;
            }

            var win = LoadWindowScene<DeckBottomOrderWindow>(ref _deckBottomOrderWindowScene,
                "res://Scenes/Net/DeckBottomOrderWindow.tscn");
            if (win == null) return false;

            AddChild(win);
            win.Setup(cards, "归位顺序",
                "这些卡要回到你的牌库底。拖动排列：左 → 右 ＝ 放回的先后（越靠左越接近牌库顶，越早摸到）");
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现（Setup 改了尺寸，必须在其后）

            win.OnConfirmed = uids =>
            {
                _deckBottomOrderWindows.Remove(seat);
                var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                if (uids != null) foreach (var u in uids) res.SelectedUids.Add(u);
                ReplyChoice(res);
                GD.Print($"[6-1] 归位顺序已回包（{res.SelectedUids.Count} 张）：{string.Join("→", res.SelectedUids)}");
                Callable.From(FlushDeckBottomOrderQueue).CallDeferred();
            };
            win.OnCancelled = () =>
            {
                _deckBottomOrderWindows.Remove(seat);
                ReplyChoice(new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = true });
                GD.Print("[6-1] 归位顺序：玩家选择按原顺序（服务端按场上原序归底）");
                Callable.From(FlushDeckBottomOrderQueue).CallDeferred();
            };

            if (_deckBottomOrderWindows.TryGetValue(seat, out var stale) && stale != null
                && GodotObject.IsInstanceValid(stale)) stale.QueueFree();
            _deckBottomOrderWindows[seat] = win;
            GD.Print($"[6-1] 归位顺序窗口已打开（座位 P{seat}，{cards.Count} 张，ctx={req.OrderContextId}）");
            return true;
        }

        /// <summary>
        /// 【2026-09·JC062/JC057 用户口径】**联机检视结果窗**：与单机 `Arena.PromptInspectCards` **1:1 同款**
        /// （`InspectWindow`：整批卡面列在**一个窗**里 + **只有一个『确认』按钮**，点击即关闭）。
        /// 待展示的牌由服务端随请求下发（`OptionCardRefs`：决策等待期间服务端不推快照），客户端用投影
        /// CardManager（`RebuildFromRef`）重建实例后渲染**卡面**（与调查/预测窗同一手法）。
        /// 回包 `ChoiceResult{Cancelled=false}`——检视**不改变任何状态**，服务端只等一个确认
        /// （确认后继续结算；JC062 的"抓一张牌"排在确认之后，见 `EffectEngine._deferredSorcery`）。
        /// 请求未带卡面引用（极旧服务端/异常）→ 返回 false 退回通用决策面板（列卡名），不静默丢检视。
        /// </summary>
        private bool OpenOnlineInspectWindow(Script.Net.ChoiceRequest req)
        {
            var cards = new List<CardInstance>();
            var clientCardMgr = _matchClient?.ClientCardManager;
            if (clientCardMgr != null && req.OptionCardRefs != null)
            {
                foreach (var r in req.OptionCardRefs)
                {
                    if (r == null) continue;
                    var inst = clientCardMgr.RebuildFromRef(r);
                    if (inst != null) cards.Add(inst);
                }
            }
            if (cards.Count == 0)
            {
                GD.PrintErr("[ArenaOl] 检视窗口：未拿到被检视牌（请求缺 OptionCardRefs），退回通用决策面板");
                return false;
            }

            var win = new InspectWindow();
            win.OnConfirmed = () =>
            {
                ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = req.RequestId,
                    Cancelled = false,   // 只有一个『确认』：不存在"取消检视"
                });
                _onlineInspectWindow = null;
                _activationSelectionBusy = false;
                GD.Print("[ArenaOl] 检视确认已回包（服务端继续结算）");
            };
            // 【2026-09 修复·同单机】**先入树、再 Init**（否则 `CardUI._Ready()` 的 `SetFace(false)`
            // 会把 `Init` 里翻好的正面盖成卡背）；`Init` 里已显式设定窗口尺寸，故随后的居中取值正确。
            AddChild(win);
            win.Init(req.Prompt, cards);
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现

            _onlineInspectWindow = win;
            _activationSelectionBusy = true;   // 决策期间本地模态（并延后快照应用，避免重建打断窗口）
            GD.Print($"[ArenaOl] 检视窗口已打开（{cards.Count} 张，只有一个确认按钮）");
            return true;
        }

        /// <summary>
        /// 【2026-10-19·选卡方案 5.4】**联机选卡窗**：把"从区域选一张牌"（墓地 / 手牌 / 牌库）渲染成
        /// 与单机 1:1 的 `CardPickWindow`（真卡面 + 所在区域标签 + 确认/取消），取代通用决策面板的一列按钮。
        ///
        /// 三条边界（照方案 5.4 的口径）：
        ///  ① **只做展示与收集**：候选集合与顺序**完全**来自服务端（`OptionUids`），客户端不增不减；
        ///  ② **信息隔离**：隐藏占位引用（对手手牌/牌库）由 `RebuildFromRef` 建成 `IsHidden` 实例 ⇒
        ///     窗内 `SetFace(!IsHidden)` 自动只画卡背，不泄露身份；
        ///  ③ **协议零改动**：回包仍是 `ChoiceResult`（`SelectedUid` / `Cancelled`）。
        /// 请求未携带可展示的卡面引用时返回 false，调用方退回通用面板（不静默丢选择）。
        /// </summary>
        private bool OpenOnlineCardPickWindow(Script.Net.ChoiceRequest req)
        {
            var mgr = _matchClient?.ClientCardManager;
            if (req == null || mgr == null) return false;

            // 【2026-11-01 修复·JC130】"从**自己的手牌**里选牌"（弃牌/封印/展示…）属于 **cat-1**
            //（用户口径："JC130 丢弃手牌需要弹出 CAT1"＝提示窗 + 手牌高亮 + 左键点选，而不是卡面网格窗）。
            // 口径来源：`选卡找卡UI优化方案` §3.1「自己手牌 ⇒ cat-1」。这里在**取目标入口**按候选实际归属判定，
            // 不依赖具体请求种类（`SelectHandCard` / `SelectZoneCard` / 多目标槽都走同一判定）。
            {
                int chooserForHand = req.PlayerId > 0 ? req.PlayerId : _viewSeat;
                var uids = req.OptionUids ?? new List<string>();
                if (uids.Count > 0 && chooserForHand == _viewSeat)
                {
                    bool allSelfHand = true;
                    foreach (var uid in uids)
                    {
                        if (string.IsNullOrEmpty(uid)) continue;
                        var inst = mgr.GetInstance(uid);
                        if (inst == null || inst.IsHidden || inst.CurrentZone != CardZone.Hand
                            || inst.OwnerId != chooserForHand)
                        { allSelfHand = false; break; }
                    }
                    if (allSelfHand && OpenOnlineSelectHandCardWindow(req)) return true;
                }
            }

            // uid → 展示引用（服务端约定 refs 与 OptionUids 同序；这里按 uid 取，防顺序漂移）
            var byUid = new Dictionary<string, Script.Net.ZoneCardRef>();
            if (req.OptionCardRefs != null)
                foreach (var r in req.OptionCardRefs)
                    if (r != null && !string.IsNullOrEmpty(r.Uid)) byUid[r.Uid] = r;

            var cards = new List<CardInstance>();
            if (req.OptionUids != null && req.OptionUids.Count > 0)
            {
                foreach (var uid in req.OptionUids)
                {
                    if (string.IsNullOrEmpty(uid)) continue;
                    if (byUid.TryGetValue(uid, out var r))
                    {
                        var inst = mgr.RebuildFromRef(r);
                        if (inst != null) cards.Add(inst);
                        continue;
                    }
                    // 【2026-11-01·用户实测"很多选牌用了遗留的老窗口"】服务端**只发 `OptionUids`、不带卡面引用**
                    // 的请求（典型：`SelectHandCard` 选展示牌 / 弃牌 / 封印取手牌）以前在这里直接 `continue`
                    // ⇒ `cards` 为空 ⇒ 本方法返回 false ⇒ 一路退到通用面板的**一列按钮（原始 UID）**，
                    // 也就是那份遗留老窗口。既然客户端自己已经有这些实例，就用它兜底：
                    // 有模板的渲卡面、隐藏占位渲卡背，总之落在**卡面网格选择窗**（cat-2 的正规出口）。
                    var local = mgr.GetInstance(uid);
                    if (local != null) cards.Add(local);
                }
            }
            else if (req.OptionCardRefs != null)
            {
                foreach (var r in req.OptionCardRefs)
                {
                    var inst = r == null ? null : mgr.RebuildFromRef(r);
                    if (inst != null) cards.Add(inst);
                }
            }

            if (cards.Count == 0)
            {
                GD.PrintErr("[ArenaOl] 选卡窗：请求既未携带卡面引用、客户端也没有对应实例，退回通用决策面板");
                return false;
            }

            // 低延迟同一帧连发两个请求时，旧窗还没被释放 ⇒ 先关掉，避免两个窗叠着（同通用面板的"每次新实例"教训）
            if (_onlinePickWindow != null && GodotObject.IsInstanceValid(_onlinePickWindow))
            {
                PopupTransition.Close(_onlinePickWindow, free: true);
                _onlinePickWindow = null;
            }

            bool allowCancel = !req.ForceChoice;
            int chooserId = req.PlayerId > 0 ? req.PlayerId : _viewSeat;
            // 【2026-11-01 用户口径】`SelectCount > 1` ⇒ 多选窗：一个窗里选满 N 张才能确认
            // （旧实现"N 张就弹 N 次窗"，貘组③ 实测"弹出了两次窗口，有点复杂"）。
            int selectCount = System.Math.Max(1, req.SelectCount);
            var pickReq = new CardPickRequest
            {
                Title = string.IsNullOrEmpty(req.Prompt) ? "选择一张牌" : req.Prompt,
                Cards = cards,
                ChooserId = chooserId,
                PlayerNameOf = SeatName,                 // 视角归一：本方/对手的称呼与服务端座位无关
                AreaIndexOf = AreaIndexInView,
                AllowCancel = allowCancel,
                CancelLabel = "取消",
                PickCount = selectCount,
                // 【XQ 批G·2026-11-03】`SelectMin >= 0` ⇒ 「至多 N 张」：确认门槛降到该下限（可 0）。
                // 服务端不传（-1）时保持旧口径（必须恰好选满）。
                MinPick = req.SelectMin,
                DistinctCardNames = req.SelectDistinctCardNames,
                RightClickDeselect = req.BeforeOpeningHand && selectCount > 1,
                PrivateChoice = req.BeforeOpeningHand,
                OnSeatShortcut = req.BeforeOpeningHand && !_viewSeatLocked ? seat => SwitchViewSeat(seat) : null,
                OnPickedMany = selectCount > 1
                    ? picked =>
                    {
                        var res = new Script.Net.ChoiceResult
                        {
                            RequestId = req.RequestId,
                            Confirmed = true,
                        };
                        var names = new List<string>();
                        foreach (var inst in picked)
                        {
                            if (inst == null) continue;
                            res.SelectedUids.Add(inst.UID);
                            names.Add(inst.PlayerTemplate?.CardName ?? inst.UID);
                        }
                        ReplyChoice(res);
                        _onlinePickWindow = null;
                        _activationSelectionBusy = false;
                        GD.Print($"[ArenaOl] 多选窗回包（{res.SelectedUids.Count} 张）：{string.Join("、", names)}");
                    }
                    : null,
                OnPicked = selectCount > 1 ? null : inst =>
                {
                    ReplyChoice(new Script.Net.ChoiceResult
                    {
                        RequestId = req.RequestId,
                        SelectedUid = inst?.UID ?? string.Empty,
                    });
                    _onlinePickWindow = null;
                    _activationSelectionBusy = false;
                    GD.Print($"[ArenaOl] 选卡窗回包：{inst?.PlayerTemplate?.CardName ?? inst?.UID}");
                },
                OnCancelled = () =>
                {
                    ReplyChoice(new Script.Net.ChoiceResult
                    {
                        RequestId = req.RequestId,
                        Cancelled = true,
                    });
                    _onlinePickWindow = null;
                    _activationSelectionBusy = false;
                    GD.Print("[ArenaOl] 选卡窗取消（Cancelled=true）");
                },
            };

            var win = new CardPickWindow();
            // **先入树、再 Init**（`CardUI._Ready()` 的 `SetFace(false)` 会盖掉 Init 里翻好的正面）
            AddChild(win);
            win.Init(pickReq);
            if (ReferenceEquals(req, _openingPickRequest))
            {
                _openingPickWindow = win;
                foreach (string uid in _openingPickDraft) win.SelectByUid(uid);
            }
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现

            _onlinePickWindow = win;
            _activationSelectionBusy = true;   // 决策期间延后快照应用，避免重建把窗口内容洗掉
            GD.Print($"[ArenaOl] 选卡窗已打开：「{pickReq.Title}」候选 {cards.Count} 张，允许取消={allowCancel}");
            return true;
        }

        /// <summary>
        /// 【2026-10-19 用户口径·cat-1/cat-2】按 **UID 列表**直接开卡面选择窗（不依赖服务端下发 `OptionCardRefs`）。
        ///
        /// 用途：候选里含 **cat-2**（资产区 / 结附或封印于角色·秘社的附属·封印）时必须走选择窗 ——
        /// 这些卡被 `Arena.Layout.CollapseMember` 折叠成角标（`Visible=false`），场上没有可点的卡面；
        /// 只给"高亮 + 提示窗"会让玩家看到"亮着却点不动"，效果直接卡死。
        ///
        /// 返回 false ⇒ 调用方**必须回退**到原路径（不要静默什么都不做）。
        /// 关闭顺序纪律：旧窗先 `QueueFree`；新窗先 `AddChild` 再 `Init`（`CardUI._Ready()` 会 `SetFace(false)`）。
        /// </summary>
        private bool TryOpenOnlineCardPickWindow(string title, System.Collections.Generic.IReadOnlyList<string> uids,
            int chooserId, string hint, bool allowCancel, string cancelLabel,
            System.Action<CardInstance> onPicked, System.Action onCancelled,
            System.Collections.Generic.IReadOnlyList<(string Uid, string Label)> areas = null,
            System.Action<string> onPickedArea = null)
        {
            var mgr = _matchClient?.ClientCardManager;
            if (mgr == null) return false;
            if (onPicked == null && onPickedArea == null) return false;
            bool hasAreaTiles = areas != null && areas.Count > 0;
            if (!hasAreaTiles && (uids == null || uids.Count == 0)) return false;

            var cards = new System.Collections.Generic.List<CardInstance>();
            var seen = new System.Collections.Generic.HashSet<string>();
            if (uids != null)
            foreach (var uid in uids)
            {
                if (string.IsNullOrEmpty(uid) || !seen.Add(uid)) continue;
                var inst = mgr.GetInstance(uid) ?? _matchClient?.ClientAreaManager?.GetAreaInstance(uid);
                if (inst != null) cards.Add(inst);
            }
            if (cards.Count == 0 && !hasAreaTiles)
            {
                GD.PrintErr($"[ArenaOl] 选卡窗（按实例）：候选 UID 一个都解析不出实例（{title}）→ 回退原路径");
                return false;
            }

            // 低延迟同一帧连发两个决策时，旧窗还没被释放 ⇒ 先关掉，避免两个窗叠着
            if (_onlinePickWindow != null && GodotObject.IsInstanceValid(_onlinePickWindow))
            {
                PopupTransition.Close(_onlinePickWindow, free: true);
                _onlinePickWindow = null;
            }

            var pickReq = new CardPickRequest
            {
                Title = string.IsNullOrEmpty(title) ? "选择一张牌" : title,
                Hint = hint,
                Cards = cards,
                ChooserId = chooserId,
                PlayerNameOf = SeatName,
                AreaIndexOf = AreaIndexInView,
                AllowCancel = allowCancel,
                CancelLabel = string.IsNullOrEmpty(cancelLabel) ? "取消" : cancelLabel,
                Areas = hasAreaTiles
                    ? new System.Collections.Generic.List<(string, string)>(areas)
                    : new System.Collections.Generic.List<(string, string)>(),
                OnPickedArea = onPickedArea == null ? null : (System.Action<string>)(uid =>
                {
                    _onlinePickWindow = null;
                    _activationSelectionBusy = false;
                    GD.Print($"[ArenaOl] 选卡窗（按实例）回包地区：{uid}");
                    onPickedArea(uid);
                }),
                OnPicked = inst =>
                {
                    _onlinePickWindow = null;
                    _activationSelectionBusy = false;
                    GD.Print($"[ArenaOl] 选卡窗（按实例）回包：{inst?.PlayerTemplate?.CardName ?? inst?.UID}");
                    onPicked?.Invoke(inst);
                },
                OnCancelled = () =>
                {
                    _onlinePickWindow = null;
                    _activationSelectionBusy = false;
                    GD.Print("[ArenaOl] 选卡窗（按实例）取消");
                    onCancelled?.Invoke();
                },
            };

            var win = new CardPickWindow();
            AddChild(win);          // **先入树、再 Init**（CardUI._Ready 的 SetFace(false) 会盖掉正面）
            win.Init(pickReq);
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现

            _onlinePickWindow = win;
            _activationSelectionBusy = true;   // 决策期间延后快照应用
            GD.Print($"[ArenaOl] 选卡窗（按实例）已打开：「{pickReq.Title}」候选 {cards.Count} 张，允许取消={allowCancel}");
            return true;
        }

        /// <summary>地区 UID → 地区编号（1-based；与 `_areaSlots` 创建顺序一致，两视角相同，不做镜像）。</summary>
        private int AreaIndexInView(string areaUid)
        {
            if (string.IsNullOrEmpty(areaUid) || _areaSlots == null) return 0;
            for (int i = 0; i < _areaSlots.Count; i++)
                if (_areaSlots[i] != null && _areaSlots[i].AreaUID == areaUid) return i + 1;
            return 0;
        }

        /// <summary>先手破平：复用单机 TieBreakWindow（确认→Cancelled=false；取消→Cancelled=true）。</summary>
        private bool OpenOnlineTieBreakWindow(Script.Net.ChoiceRequest req)
        {
            var win = LoadWindowScene<TieBreakWindow>(ref _tieBreakWindowScene, "res://Scenes/CombatResolution/TieBreakWindow.tscn");
            if (win == null) return false;

            AddChild(win);
            win.Configure(req.AreaNo, (CombatManager.CombatType)req.CombatTypeValue, confirmed =>
            {
                ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = req.RequestId,
                    Cancelled = !confirmed,
                });
                _onlineCombatWindowOpen = false;
                _activationSelectionBusy = false;
                GD.Print($"[ArenaOl] 先手破平回包：{(confirmed ? "确认" : "取消")}");
            });
            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现

            _onlineCombatWindowOpen = true;
            _activationSelectionBusy = true;
            return true;
        }

        /// <summary>
        /// 支付/横置二选一（JC068 阿格斯IV「准备维护」）：对齐单机 `Arena.PromptPayOrTap` 的弹窗——
        /// 两个选项（支付 N / 横置来源卡）、费用不足时"支付"置灰、强制选择（无取消、点窗外不关闭）。
        /// 联机不做本地结算：选中后回 `ChoiceResult{Pay=...}`，由服务端 `ResolvePrepareUpkeep` 落地。
        /// </summary>
        private bool OpenOnlinePayOrTapWindow(Script.Net.ChoiceRequest req)
        {
            if (_onlinePayOrTapWindow != null && GodotObject.IsInstanceValid(_onlinePayOrTapWindow))
                PopupTransition.Close(_onlinePayOrTapWindow, free: true);

            var win = new OnlinePayOrTapWindow();
            AddChild(win);

            // 来源卡名（单机文案为"横置阿格斯IV"）：由请求的 SourceUid 在投影世界里解析
            string sourceName = string.IsNullOrEmpty(req.SourceUid) ? null : ResolveChoiceLabel(req.SourceUid);
            if (string.IsNullOrEmpty(sourceName) || sourceName == "（未命名）")
                sourceName = "来源卡";

            string payLabel = $"支付{req.PayAmount}（横置1张资产区牌）";
            string tapLabel = $"横置{sourceName}";
            win.Init(req.Prompt, payLabel, !req.PayAllowed, tapLabel, pay =>
            {
                ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = req.RequestId,
                    Pay = pay,
                    Cancelled = false,
                });
                _onlinePayOrTapWindow = null;
                _activationSelectionBusy = false;
                GD.Print($"[ArenaOl] 准备维护回包：{(pay ? $"支付{req.PayAmount}" : "横置")}");
            });

            WindowCenter.PopupCentered(win);   // 【2026-10-20·用户口径】弹窗居中唯一实现

            _onlinePayOrTapWindow = win;
            _activationSelectionBusy = true;   // 决策期间本地模态（并延后快照应用，避免重建打断窗口）
            GD.Print($"[ArenaOl] 准备维护窗口已打开（支付{req.PayAmount}，可支付={req.PayAllowed}，来源={sourceName}）");
            return true;
        }

        /// <summary>
        /// 触发/效果选目标：对齐单机 `TriggerInteractionCoordinator.RequestTargetSelection` ——
        /// 复用联机既有"场上点击选目标"状态机（`TargetSelectionWindow` + 合法目标高亮），点选合法目标即回包；
        /// 是否可以取消由服务端请求声明。
        /// 目标可为**场上卡**（`OptionUids` 指向卡实例）或**地区**（机动类触发，指向地区 UID）。
        /// </summary>
        private bool OpenOnlineTargetSelectionWindow(Script.Net.ChoiceRequest req)
            => OpenOnlineFieldTargetSelection(req, extraLabel: null, onExtra: null);

        /// <summary>
        /// 【2026-09·K15 多目标·联机】**场上点选**取目标（含"出口按钮"）：
        /// 与单机 `Arena.PromptMultiTargets` 的 `AskSlotByFieldClick` 同款——
        /// 候选在场上看得见的槽（争夺区角色/暗藏者/附属/秘社/地区）走"**高亮 + 点击**"，
        /// **不弹候选列表窗**（用户口径："选择查看的暗藏者应该选择场上的高亮暗藏者，而不是弹出选择框"）。
        /// `extraLabel` 非空时把窗口备用按钮用作该槽的出口（可留空 → 回空 UID；必选 → 回 Cancelled）。
        /// </summary>
        private bool OpenOnlineFieldTargetSelection(Script.Net.ChoiceRequest req, string extraLabel,
            System.Action onExtra)
        {
            // 区分"卡目标"与"地区目标"：能解析为地区 UID 的走地区高亮（对齐单机 trigger.IsAreaTarget 分支）
            var areaUids = new List<string>();
            var cardUids = new List<string>();
            foreach (var uid in req.OptionUids ?? new List<string>())
            {
                if (string.IsNullOrEmpty(uid)) continue;
                if (IsKnownAreaUid(uid)) areaUids.Add(uid);
                else cardUids.Add(uid);
            }

            var pickMgr = _matchClient?.ClientCardManager;
            int pickChooser = req.PlayerId > 0 ? req.PlayerId : _viewSeat;
            var candInsts = new List<CardInstance>();
            int missing = 0;
            foreach (var u in cardUids)
            {
                var inst = pickMgr?.GetInstance(u);
                if (inst != null) candInsts.Add(inst);
                else missing++;
            }

            // 【2026-11-12·用户实测"UI 上无法选择那张卡"】服务端下发的候选里有卡在**本地投影里找不到实例**
            // （典型：请求早于快照到达，那张刚被 MOVE/夺控的卡客户端还没有）⇒ 场点通道必然"看得见窗、点不到卡"，
            // 而且旧实现是**静默少一张**（`candInsts` 少一个，高亮与命中也跟着少），玩家只会觉得"这张选不了"。
            // 场上点选既然一定失败，就不要硬撑：退回通用决策面板（按卡名列按钮），至少能把选择交回给玩家。
            if (missing > 0)
            {
                GD.PrintErr($"[ArenaOl] 取目标候选有 {missing}/{cardUids.Count} 张在本地投影里找不到实例"
                          + $"（快照未落地？）⇒ 场上点选必然点不到，退回通用决策面板：{req.Prompt}");
                return false;
            }

            // 【2026-10-29·收敛执行器】形态**只算一次**，然后整单交给 `PresentPick`：
            //  · 卡目标全 cat-1 ⇒ `FieldSingle`（场上高亮 + 点击）；
            //  · 含任意 cat-2（资产区 / 结附于角色·秘社的附属）⇒ `CardGridWindow`
            //    ——这些卡被折叠成角标、场上没有可点卡面，高亮也点不动（JC107 的原始事故）。
            // 服务端按 `TargetKind` 的"类级别"下发（`TargetZonePool.IsFieldVisibleSpec`），
            // 所以"结附于角色"的附属也会被塞进场点通道 ⇒ 客户端必须按**实例**再分一次。
            var kind = CardPickChannel.Decide(candInsts, pickChooser, multiSelect: false);
            if (kind == PickPresentation.CardGridWindow)
            {
                foreach (var uid in areaUids)
                {
                    var area = _matchClient?.ClientAreaManager?.GetAreaInstance(uid);
                    if (area != null) candInsts.Add(area);
                }
            }

            // 提示按该槽的动作语义给：`SlotHint` 是卡文口径（如"将你墓地中的角色牌以暗藏者状态置于该地区"），
            // 不再由 UI 硬编码移动提示（那是移动类效果的说法，套到 JC092 这类"置于地区"上就是错误提示）。
            string slotHint = req.SlotHint;
            string hint;
            if (cardUids.Count == 0 && areaUids.Count > 0)
                hint = string.IsNullOrEmpty(slotHint)
                    ? "请点击一个高亮的地区。"
                    : $"请点击一个高亮的地区（{slotHint}）。";
            else if (areaUids.Count > 0)
                hint = "请选择一张卡或一个地区。";
            else
                hint = "请在场上选择合法目标卡（点击场上卡或秘社完成选择）。";

            var captured = req;
            bool optionalSlot = captured.SlotFieldVisible && captured.SlotOptional;
            var call = new PickCall
            {
                Title = captured.Prompt ?? "请选择目标",
                Hint = hint,
                ChooserId = pickChooser,
                Cards = candInsts,
                CardUids = cardUids,
                AreaUids = areaUids,
                AllowCancel = !captured.ForceChoice || optionalSlot,
                CancelLabel = optionalSlot ? "不选（留空该槽）" : "取消",
                ExtraLabel = extraLabel,
                ChoiceRequest = captured,        // `FieldSingle` 的默认回包（OnServerChoiceTargetPicked）要用
                OnExtra = onExtra == null ? null : (System.Action)(() =>
                {
                    ClearActivationTargetSelection();
                    _pendingChoiceTargetRequest = null;
                    onExtra();
                }),
            };

            // 卡面网格窗的回包与"场上点选"不同：它不经过 `_pendingChoiceTargetRequest`（本形态不置该字段），
            // 所以回调自己带 RequestId。空 UID ＝ 该槽留空（服务端按 `SlotOptional` 复检）；
            // 必选槽的取消 ＝ 取消整次打出。
            if (kind != PickPresentation.FieldSingle)
            {
                call.OnSinglePicked = uid => ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = captured.RequestId,
                    SelectedUid = uid ?? string.Empty,
                });
                call.OnCancelled = () => ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = captured.RequestId,
                    SelectedUid = optionalSlot ? string.Empty : null,
                    Cancelled = !optionalSlot,
                });
            }
            else if (call.AllowCancel && onExtra == null)
            {
                call.OnCancelled = () =>
                {
                    if (_pendingChoiceTargetRequest?.RequestId != captured.RequestId) return;
                    _pendingChoiceTargetRequest = null;
                    ClearActivationTargetSelection();
                    ReplyChoice(new Script.Net.ChoiceResult { RequestId = captured.RequestId, Cancelled = true });
                };
            }

            if (PresentPick(kind, call))
            {
                if (kind != PickPresentation.FieldSingle)
                    GD.Print($"[ArenaOl] 取目标走{(kind == PickPresentation.CardGridWindow ? "选择窗（候选含 cat-2）" : "隐藏列表")}"
                        + $"：{captured.Prompt}｜卡候选 {cardUids.Count} 张");
                return true;
            }

            // 呈现失败（形态无实现 / 窗口装置不可用）⇒ 交回调用方兜底（通用决策面板的按钮列表）
            GD.PrintErr($"[ArenaOl] 取目标呈现失败（{kind}）⇒ 退回通用决策面板：{captured.Prompt}");
            return false;
        }

        /// <summary>
        /// 【2026-09·K15 多目标·联机】逐槽 `MultiTargetSlot` 请求的落地：
        ///  · 该槽候选**在场上看得见**（服务端经 `ChoiceRequest.SlotFieldVisible` 下发同一份判定，
        ///    客户端不重算规则）→ 走"**场上高亮 + 点击**"（`OpenOnlineFieldTargetSelection`）；
        ///  · 否则（区域牌堆/玩家槽/无候选）→ 返回 false，退回通用决策面板的按钮列表
        ///    （那里有"留空该槽 / 取消（不打出）"出口）。
        /// 回包：选中 → `SelectedUid`；出口 → 可留空回**空 UID**、必选回 `Cancelled=true`（服务端权威复检）。
        /// </summary>
        private bool OpenOnlineMultiTargetSlotWindow(Script.Net.ChoiceRequest req)
        {
            if (!req.SlotFieldVisible) return false;
            bool optional = req.SlotOptional;
            string extraLabel = optional ? "不选（留空该槽）" : "取消（不打出）";
            var captured = req;
            return OpenOnlineFieldTargetSelection(req, extraLabel, () =>
            {
                ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = captured.RequestId,
                    SelectedUid = "",                 // 空 UID ＝ 该槽留空（服务端按 SlotOptional 复检）
                    Cancelled = !optional,            // 必选槽的出口＝取消整次打出
                });
                _activationSelectionBusy = false;
                GD.Print($"[ArenaOl] 多目标槽出口回包：{(optional ? "留空该槽" : "取消整次打出")}");
            });
        }

        /// <summary>
        /// 【2026-09 用户口径 JC062/JC021·联机】**"一个窗 + 场上高亮 + 左键选择/右键取消 + 确认/取消"**：
        /// 服务端把整组候选与上限/下限**一次性**下发（`Kind.FieldMultiPick`，与单机
        /// `MultiTargetSlots.FieldPickPlan` **同源**），本方法用与单机**同一个窗口**
        /// （`TargetSelectionWindow` 的多选模式）呈现，回包 `SelectedUids`（已选卡，有序）＋
        /// `SelectedAreaUids`（已选地区）。
        ///
        /// 客户端只做**展示层约束**（服务端已给上限/下限）：至多 N 张卡、每个玩家场上的角色至多 1 个、
        /// 地区至多 1 个且"必选时没选不能确认"、"选了地区后该地区内的角色不可选"（＝禁止原地移动）；
        /// **合法性由服务端 `MultiTargetSlots.Validate` 权威复检**（客户端不重算规则）。
        /// </summary>
        /// <summary>
        /// 【2026-10-29·收敛执行器】`Kind.FieldMultiPick`（服务端一次性聚合下发的整窗多选）也走统一判定。
        ///
        /// 此前这个分派分支**直接开门**（`OpenOnlineFieldMultiPickWindow`），绕过了 `Decide` ⇒
        /// 它成为唯一一个"候选里含 cat-2 也会硬走场上高亮"的漏口（高亮了点不到）。
        /// 现在：全 cat-1 ⇒ `FieldMultiConfirm`；含 cat-2 ⇒ **卡面网格不支持多选**，这是已知缺口，
        /// 报错后退回场上多选（不静默降级——静默降级会让"点不到"重新变成偶发难查的 UI 现象）。
        /// </summary>
        private bool OpenOnlineFieldMultiPickWindowViaPresent(Script.Net.ChoiceRequest req)
        {
            var mgr = _matchClient?.ClientCardManager;
            int chooser = req.PlayerId > 0 ? req.PlayerId : _viewSeat;
            var insts = new List<CardInstance>();
            foreach (var u in req.OptionUids ?? new List<string>())
            {
                if (string.IsNullOrEmpty(u)) continue;
                var inst = mgr?.GetInstance(u);
                if (inst != null) insts.Add(inst);
            }

            var kind = CardPickChannel.DecideMultiPick(insts, chooser,
                hasAreaSlot: req.OptionAreaUids != null && req.OptionAreaUids.Count > 0);

            // ①② 两个可用形态合用同一份入参，**只经 `PresentPick` 这一个出口**（判定↔出口一一对应，
            // 见 `CardPickChannelTests.TestWiring_取目标链路必须过统一判定与出口`）：
            //  · `FieldMultiConfirm` = 场上高亮多选（全 cat-1，或"cat-2 + 有地区槽"的已知缺口）；
            //  · `CardGridWindow`    = 卡面网格多选（【批4·XQ020】含 cat-2 且无地区槽）。
            // 用户口径（原话）："目前不论有没有包含 CAT2 的卡都只能点选场上的高亮卡；
            // 查看开窗规则，**有符合条件的 CAT2 卡时应该弹出候选窗**" —— 那些被折叠成角标的 cat-2 卡
            // 在场上根本点不到，旧实现却在这里直接放弃并退回场上多选。
            if (kind == PickPresentation.FieldMultiConfirm || kind == PickPresentation.CardGridWindow)
                return PresentPick(kind, new PickCall
                {
                    Title = string.IsNullOrEmpty(req.Prompt) ? "请选择目标" : req.Prompt,
                    ChooserId = chooser,
                    Cards = insts,
                    CardUids = req.OptionUids ?? new List<string>(),
                    ChoiceRequest = req,
                    AllowCancel = !req.ForceChoice,
                    CancelLabel = "取消（不打出）",
                    MinCount = req.MultiMinCards,
                    MaxCount = req.MultiMaxCards > 0 ? req.MultiMaxCards : insts.Count,
                    OnMultiConfirmed = uids =>
                    {
                        var res = new Script.Net.ChoiceResult { RequestId = req.RequestId, Confirmed = true };
                        res.SelectedUids.AddRange(uids);
                        ReplyChoice(res);
                        GD.Print($"[ArenaOl] 【多选·卡面网格】回包 {res.SelectedUids.Count} 张：{string.Join("、", res.SelectedUids)}");
                    },
                    OnCancelled = () =>
                    {
                        ReplyChoice(new Script.Net.ChoiceResult { RequestId = req.RequestId, Cancelled = true });
                        GD.Print("[ArenaOl] 【多选·卡面网格】取消 → 回包 Cancelled（不打出、不扣费）");
                    },
                });

            GD.PrintErr($"[ArenaOl] FieldMultiPick 候选判成 {kind}（含 cat-2 且有地区槽）⇒ 网格窗画不出地区候选，"
                + "退回场上多选（已知缺口：多选 + cat-2 + 地区槽没有对应形态）");
            return OpenOnlineFieldMultiPickWindow(req);
        }

        /// <summary>
        /// 【批4·2026-11-12 用户实测·XQ020】`Kind.FieldMultiPick` 的**卡面网格多选**形态。
        ///
        /// 与场上多选的唯一区别是"在哪儿点"：cat-2 卡（结附于角色的附属 / 资产区 / 被折叠的卡）
        /// 场上没有可点卡面，只能在网格窗里认卡面点选。因此本形态只处理**纯卡槽**的请求
        /// （有地区槽时由 `CardPickChannel.DecideMultiPick` 挡回去，网格窗画不出地区）。
        ///
        /// 回包与场上多选**同构**：`Confirmed=true` ＋ `SelectedUids`（顺序＝点击顺序，
        /// 服务端按"先选先归槽"映射到各卡槽）。下限/上限取服务端下发的 `MultiMinCards`/`MultiMaxCards`，
        /// 客户端只做展示层约束，合法性仍由服务端 `MultiTargetSlots.Validate` 权威复检。
        ///
        /// 仍走 `PresentPick` 这个**唯一出口**（由 `PresentCardGridWindow` 按 `OnMultiConfirmed` 分岔），
        /// 不另开一条"自己弹窗自己回包"的旁路 —— 否则 `CardPickChannelTests` 的"判定↔出口一一对应"契约就破了。
        /// </summary>
        private bool PresentCardGridWindowMulti(PickCall call)
        {
            if (call == null || call.OnMultiConfirmed == null) return false;
            var mgr = _matchClient?.ClientCardManager;
            if (mgr == null) return false;

            var cards = new List<CardInstance>();
            var seen = new HashSet<string>();
            foreach (var c in call.Cards)
                if (c != null && !string.IsNullOrEmpty(c.UID) && seen.Add(c.UID)) cards.Add(c);
            if (cards.Count == 0)
                foreach (var u in call.CardUids)
                {
                    if (string.IsNullOrEmpty(u) || !seen.Add(u)) continue;
                    var inst = mgr.GetInstance(u);
                    if (inst != null) cards.Add(inst);
                }
            if (cards.Count == 0) return false;

            int maxCards = call.MaxCount > 0 ? call.MaxCount : cards.Count;
            int minCards = System.Math.Max(0, call.MinCount);

            // 同一帧连发时旧窗先释放，避免两窗叠着（与 `TryOpenOnlineCardPickWindow` 同纪律）
            if (_onlinePickWindow != null && GodotObject.IsInstanceValid(_onlinePickWindow))
            {
                PopupTransition.Close(_onlinePickWindow, free: true);
                _onlinePickWindow = null;
            }

            var pickReq = new CardPickRequest
            {
                Title = string.IsNullOrEmpty(call.Title) ? "请选择目标" : call.Title,
                Hint = string.IsNullOrEmpty(call.Hint)
                    ? "点选候选卡（按点击顺序生效），选够后按「确认」" : call.Hint,
                Cards = cards,
                ChooserId = call.ChooserId,
                PlayerNameOf = SeatName,
                AreaIndexOf = AreaIndexInView,
                AllowCancel = call.AllowCancel,
                CancelLabel = string.IsNullOrEmpty(call.CancelLabel) ? "取消" : call.CancelLabel,
                PickCount = maxCards,
                MinPick = minCards,
                TimeMarkerLimits = call.TimeMarkerLimits,
                OnPickedMany = picked =>
                {
                    var uids = new List<string>();
                    foreach (var inst in picked)
                        if (inst != null && !string.IsNullOrEmpty(inst.UID)) uids.Add(inst.UID);
                    _onlinePickWindow = null;
                    _activationSelectionBusy = false;
                    call.OnMultiConfirmed.Invoke(uids);
                },
                OnCancelled = () =>
                {
                    _onlinePickWindow = null;
                    _activationSelectionBusy = false;
                    call.OnCancelled?.Invoke();
                },
            };

            var win = new CardPickWindow();
            // **先入树、再 Init**（`CardUI._Ready()` 的 `SetFace(false)` 会盖掉正面）
            AddChild(win);
            win.Init(pickReq);
            WindowCenter.PopupCentered(win);

            _onlinePickWindow = win;
            _activationSelectionBusy = true;   // 决策期间延后快照应用，避免重建把窗口内容洗掉
            GD.Print($"[ArenaOl] 【多选·卡面网格】已打开「{pickReq.Title}」候选 {cards.Count} 张，"
                + $"需选 {minCards}~{maxCards} 张（含 cat-2 ⇒ 只能开窗）");
            return true;
        }

        private bool OpenOnlineFieldMultiPickWindow(Script.Net.ChoiceRequest req)
        {
            EnsureTargetWindow();
            if (_onlineTargetWindow == null)
            {
                GD.PrintErr("[ArenaOl] FieldMultiPick：选目标窗不可用 → 退回通用决策面板（按钮式）");
                return false;
            }
            _onlineMultiPickRequest = req;
            _onlineMultiPickActive = true;
            _onlineMultiPickCards.Clear();
            _onlineMultiPickAreas.Clear();
            _onlineMultiPickCardUids.Clear();
            foreach (var u in req.OptionUids ?? new List<string>())
                if (!string.IsNullOrEmpty(u)) _onlineMultiPickCardUids.Add(u);
            _onlineMultiPickAreaUids.Clear();
            foreach (var u in req.OptionAreaUids ?? new List<string>())
                if (!string.IsNullOrEmpty(u)) _onlineMultiPickAreaUids.Add(u);

            _activationSelectionBusy = true;      // 决策期间本地模态（并延后快照应用，避免重建打断窗口）
            _activationTargetActive = false;      // 多选不是"点一下即完成"，用独立状态机
            _activationTargetSource = null;
            _activationTargetAbility = null;
            _pendingPlayCardUid = null;
            _pendingChoiceTargetRequest = req;

            _onlineTargetWindow.OnTargetPicked = null;
            _onlineTargetWindow.OnExtra = null;
            _onlineTargetWindow.OnCancelled = () =>
            {
                var captured = _onlineMultiPickRequest;
                ClearOnlineMultiPick();
                if (captured == null) return;
                ReplyChoice(new Script.Net.ChoiceResult
                {
                    RequestId = captured.RequestId,
                    Cancelled = true,
                });
                GD.Print("[ArenaOl] 【一个窗多选】取消 → 回包 Cancelled（不打出、不扣费）");
            };
            _onlineTargetWindow.OnMultiConfirmed = () =>
            {
                var captured = _onlineMultiPickRequest;
                if (captured == null) return;
                if (!OnlineMultiPickCanConfirm())
                {
                    GD.Print("[ArenaOl] 【一个窗多选】当前不满足确认条件 → 忽略确认键");
                    return;
                }
                var res = new Script.Net.ChoiceResult { RequestId = captured.RequestId, Confirmed = true };
                res.SelectedUids.AddRange(_onlineMultiPickCards);
                res.SelectedAreaUids.AddRange(_onlineMultiPickAreas);
                ClearOnlineMultiPick();
                ReplyChoice(res);
                GD.Print($"[ArenaOl] 【一个窗多选】确认 → 回包：卡 {res.SelectedUids.Count} 张、地区 {res.SelectedAreaUids.Count} 个");
            };
            _onlineTargetWindow.SetBlocking(false);   // 点击穿透到场上卡/地区
            _onlineTargetWindow.OpenMultiPick("左键选择右键取消");
            RefreshOnlineMultiPick();
            return true;
        }

        /// <summary>多选：按当前选择重算"还能点谁 + 高亮 + 标题 + 确认可用性"（与单机 `RefreshMultiPick` 同口径）。</summary>
        private void RefreshOnlineMultiPick()
        {
            var req = _onlineMultiPickRequest;
            if (req == null || _onlineTargetWindow == null) return;

            // 【2026-09 用户口径 JC021】**已选地区后必须取消"位于该地区内的角色"的选择**（禁止原地移动）：
            // 用户口径："JC021选择地区后需要取消本地区内的角色选择"。单机由 `FieldPickPlan`（候选收缩 ⇒
            // 协调器剔除失效选择）天然满足；联机客户端没有引擎计划，故在此按"已选地区 + 卡的 ZoneDetailId"自行剔除。
            int pruned = _onlineMultiPickCards.RemoveAll(u => OnlineMultiPickIsInChosenArea(u));
            if (pruned > 0)
                GD.Print($"[ArenaOl] 【一个窗多选】选了地区后自动取消 {pruned} 个位于该地区内的角色选择（禁止原地移动）");

            // 卡候选：服务端候选 − 已选 −（已选地区时）该地区内的角色（禁止原地移动）
            _onlineMultiPickCandCards.Clear();
            if (_onlineMultiPickCards.Count < req.MultiMaxCards)
                foreach (var u in _onlineMultiPickCardUids)
                    if (!_onlineMultiPickCards.Contains(u) && !OnlineMultiPickIsInChosenArea(u))
                        _onlineMultiPickCandCards.Add(u);
            // 地区候选：地区槽未选（上限 1）时全部候选
            _onlineMultiPickCandAreas.Clear();
            if (req.MultiMaxAreas > 0 && _onlineMultiPickAreas.Count < req.MultiMaxAreas)
                _onlineMultiPickCandAreas.AddRange(_onlineMultiPickAreaUids);

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                // 高亮＝**可点候选 ∪ 已选中**（选中的卡继续保持"亮着"，否则玩家会以为选择丢了）
                bool on = _onlineMultiPickCandCards.Contains(ui.Instance.UID)
                          || _onlineMultiPickCards.Contains(ui.Instance.UID);
                ui.SetTargetHighlight(on);
                ui.SetPickedHighlight(_onlineMultiPickCards.Contains(ui.Instance.UID));
            }
            HighlightOnlineCouncilTargets(false);   // 本形状的候选只有争夺区卡与地区（不涉及秘社）
            _activationLegalCardUids.Clear();
            foreach (var u in _onlineMultiPickCandCards) _activationLegalCardUids.Add(u);
            _activationLegalAreaUids.Clear();
            foreach (var u in _onlineMultiPickCandAreas) _activationLegalAreaUids.Add(u);
            foreach (var u in _onlineMultiPickAreas) _activationLegalAreaUids.Add(u);   // 已选地区也要能右键取消
            ApplyOnlineAreaHighlights();
            // 多选里地区点击是"切换选择"，不是"点完即回包" ⇒ 覆盖上面的单击回包回调；
            // `SetSelected` 用**另一个通道**（`Modulate`）强调"已选中"，与"可选"黄色高亮区分。
            if (_areaSlots != null)
                foreach (var slot in _areaSlots)
                {
                    if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                    bool candidate = _onlineMultiPickCandAreas.Contains(slot.AreaUID);
                    bool selected = _onlineMultiPickAreas.Contains(slot.AreaUID);
                    slot.SetSelected(selected);
                    if (candidate || selected) slot.SetHighlight(true);
                    if (!candidate && !selected) continue;
                    slot.OnAreaClicked = candidate
                        ? new Action<string>(uid => ToggleOnlineMultiPickArea(uid, rightClick: false))
                        : null;
                    slot.OnAreaRightClicked = new Action<string>(uid => ToggleOnlineMultiPickArea(uid, rightClick: true));
                }

            string cardLabel = string.IsNullOrEmpty(req.MultiCardLabel) ? "目标角色" : req.MultiCardLabel;
            string areaLabel = string.IsNullOrEmpty(req.MultiAreaLabel) ? "目标地区" : req.MultiAreaLabel;
            string title = req.MultiMaxAreas > 0
                ? $"请选择{cardLabel}（{_onlineMultiPickCards.Count}/{req.MultiMaxCards}）和{areaLabel}（{_onlineMultiPickAreas.Count}/{req.MultiMaxAreas}）"
                : $"请选择{cardLabel}：已选择（{_onlineMultiPickCards.Count}/{req.MultiMaxCards}）";
            bool canOk = OnlineMultiPickCanConfirm();
            _onlineTargetWindow.SetMultiPick("左键选择右键取消", title, canOk);
            GD.Print($"[ArenaOl] 【一个窗多选】{title}｜可点卡 {_onlineMultiPickCandCards.Count}、可点地区 {_onlineMultiPickCandAreas.Count}，可确认={canOk}");
        }

        /// <summary>多选："确认"是否可用（至少 N 张卡；地区必选时必须已选地区）。</summary>
        private bool OnlineMultiPickCanConfirm()
        {
            var req = _onlineMultiPickRequest;
            if (req == null) return false;
            return _onlineMultiPickCards.Count >= req.MultiMinCards
                   && _onlineMultiPickCards.Count <= req.MultiMaxCards
                   && _onlineMultiPickAreas.Count <= System.Math.Max(0, req.MultiMaxAreas)
                   && (!req.MultiAreaRequired || _onlineMultiPickAreas.Count >= 1);
        }

        /// <summary>该卡是否位于"已选中的地区"内（FAQ：不能原地移动 ⇒ 选了地区后该地区内角色不可选）。</summary>
        private bool OnlineMultiPickIsInChosenArea(string cardUid)
        {
            if (_onlineMultiPickAreas.Count == 0 || string.IsNullOrEmpty(cardUid)) return false;
            var inst = _matchClient?.ClientCardManager?.GetInstance(cardUid);
            if (inst == null) return false;
            return _onlineMultiPickAreas.Contains(inst.ZoneDetailId);
        }

        /// <summary>多选：左键＝加选（受"至多 N 张"与"每个玩家场上的角色至多 1 个"约束）；右键＝取消该选择。</summary>
        private void ToggleOnlineMultiPickCard(string uid, bool rightClick)
        {
            if (string.IsNullOrEmpty(uid)) return;
            if (rightClick)
            {
                if (_onlineMultiPickCards.Remove(uid)) RefreshOnlineMultiPick();
                return;
            }
            if (!_onlineMultiPickCandCards.Contains(uid)) return;
            if (_onlineMultiPickRequest?.MultiSameControllerOnce == true)
            {
                var inst = _matchClient?.ClientCardManager?.GetInstance(uid);
                if (inst != null)
                    foreach (var picked in _onlineMultiPickCards)
                    {
                        var p = _matchClient?.ClientCardManager?.GetInstance(picked);
                        if (p != null && p.ControllerId == inst.ControllerId)
                        {
                            GD.Print($"[ArenaOl] 【一个窗多选】每个玩家场上的角色只能选一个 → 忽略 {uid}");
                            return;
                        }
                    }
            }
            _onlineMultiPickCards.Add(uid);
            RefreshOnlineMultiPick();
        }

        /// <summary>多选：左键点地区＝选择/换选（至多 1 个）；右键＝取消该地区（**已选中的也要能取消**）。</summary>
        private void ToggleOnlineMultiPickArea(string areaUid, bool rightClick)
        {
            if (string.IsNullOrEmpty(areaUid)) return;
            if (rightClick)
            {
                // 先处理取消，再判候选（否则"已选中后不再是候选"会让右键失效 —— 用户实测"无法右键取消地区选择"）
                if (_onlineMultiPickAreas.Remove(areaUid)) RefreshOnlineMultiPick();
                return;
            }
            if (!_onlineMultiPickCandAreas.Contains(areaUid)) return;
            var req = _onlineMultiPickRequest;
            if (req == null || req.MultiMaxAreas <= 0) return;
            if (_onlineMultiPickAreas.Count >= req.MultiMaxAreas) _onlineMultiPickAreas.Clear();   // 上限即"一个地区" ⇒ 直接换选
            _onlineMultiPickAreas.Add(areaUid);
            RefreshOnlineMultiPick();
        }

        /// <summary>多选收尾：清状态/清高亮/关窗/解除本地模态（回包前调用，避免复用时残留）。</summary>
        private void ClearOnlineMultiPick()
        {
            // 已选卡从“还能选择”的集合移出过，收尾仍须清掉它们的高亮。
            foreach (var uid in _onlineMultiPickCardUids)
            {
                _activationLegalCardUids.Add(uid);
                FindCardUiByUid(uid)?.SetPickedHighlight(false);
            }
            _onlineMultiPickActive = false;
            _onlineMultiPickRequest = null;
            _onlineMultiPickCards.Clear();
            _onlineMultiPickAreas.Clear();
            _onlineMultiPickCandCards.Clear();
            _onlineMultiPickCandAreas.Clear();
            _onlineMultiPickCardUids.Clear();
            _onlineMultiPickAreaUids.Clear();
            _pendingChoiceTargetRequest = null;
            ClearActivationTargetSelection();
        }

        // ==================== 【2026-10-27 / NP79·2026-11-21】按地区分配一个总量：点选场上高亮地区 ====================
        //
        // 同一个窗形服务两种语义（**分配机制只有这一份实现**，别复制第二份）：
        //  · `Kind.CurbMarks`（P4 遏制 X）＝**恰好** X 个：被遏制者按地区移除自己拥有的势力标志；
        //  · `Kind.AreaAllocation`（NP79，CQ014②）＝**至多** `Amount` 个、至少 `AmountMin` 个：
        //    在至多 N 个地区上生成至多 N 个指示物。
        // 两者只在"文案"（标题 / 动作词 / 受事对象 / 确认键）与"需要多少才可确认"上不同，
        // 而文案一律由**服务端**给出（`WindowTitle`/`AmountVerb`/`AmountObject`/`ConfirmLabel`），
        // 客户端不猜规则（与 `OptionLabels` 同一纪律）。

        /// <summary>
        /// 【遏制X·联机】服务端下发 `Kind.CurbMarks`（`OptionUids`=地区、`OptionMaxAmounts`=每地区上限、`Amount`=X），
        /// 客户端按用户口径做成**纯场上点选**：所有候选地区画黄框，左键 **+1**、右键 **−1**，
        /// 地区槽位右上角显示"已移除 n/上限"，屏幕底边一条**非阻塞**确认条实时显示"已移除 n/X"，
        /// **分配满 X 才能确认**。
        ///
        /// 【2026-10-30 二次口径·关键】确认条**必须是 `Control` 且贴底边**：
        /// 旧实现是居中 520×420 的 `Window`，正好压住 `AreasContainer`（y 250~790）的中段，
        /// 被盖住的地区鼠标事件全进了子窗口 ⇒ 用户实测"直接点击地区无效"。
        ///
        /// 为什么不用数值输入框：`SpinBox` 是 Web 端红线（滚轮/触摸都不好用），且"点地区"才是这类
        /// "按地区分配"最自然的手感（与 `MultiTargetSlot`/`FieldMultiPick` 同一套场上高亮语汇）。
        /// 服务端仍按 `OptionMaxAmounts` 逐地区钳制、按 X 补齐（`CurbRule.ResolveViaGatewayAsync`），客户端只做展示层约束。
        /// 返回 false ⇒ 退回通用决策面板（按钮式 ±，仍无 `SpinBox`）。
        /// </summary>
        private bool OpenOnlineCurbMarksWindow(Script.Net.ChoiceRequest req)
            => OpenOnlineAreaAllocationWindow(req);

        /// <summary>
        /// 【NP79·2026-11-21】"按地区分配一个总量"的开窗实现（`CurbMarks` / `AreaAllocation` 共用）。
        /// 语义开关：`AmountIsMax`（至多）／`AmountMin`（下限）／文案四项。
        /// `CurbMarks` 的旧行为逐字不变（恰好 X、遏制文案、确认键"确认分配"）。
        /// </summary>
        private bool OpenOnlineAreaAllocationWindow(Script.Net.ChoiceRequest req)
        {
            // ---- 文案与语义：遏制走既有口径，其余按服务端下发 ----
            bool isCurb = req.RequestKind == Script.Net.ChoiceRequest.Kind.CurbMarks;
            _allocAtMost = !isCurb && req.AmountIsMax;
            _allocAmountMin = _allocAtMost ? System.Math.Max(0, req.AmountMin) : 0;
            _allocTitle = isCurb ? "遏制" : (string.IsNullOrEmpty(req.WindowTitle) ? "分配" : req.WindowTitle);
            _allocVerb = isCurb ? "移除" : (string.IsNullOrEmpty(req.AmountVerb) ? "分配" : req.AmountVerb);
            _allocObject = isCurb ? "势力标志" : (req.AmountObject ?? "");
            _allocConfirmLabel = (isCurb || string.IsNullOrEmpty(req.ConfirmLabel)) ? "确认分配" : req.ConfirmLabel;

            _allocAreaOrder.Clear();
            _allocCaps.Clear();
            _allocAssigned.Clear();
            for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++)
            {
                string uid = req.OptionUids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                int cap = (req.OptionMaxAmounts != null && i < req.OptionMaxAmounts.Count)
                    ? req.OptionMaxAmounts[i]
                    : req.Amount;      // 旧服务端未下发上限 ⇒ 退化为总上限（服务端仍会权威复检）
                if (cap <= 0) continue;
                if (_allocCaps.ContainsKey(uid)) continue;
                _allocAreaOrder.Add(uid);
                _allocCaps[uid] = cap;
                _allocAssigned[uid] = 0;
            }
            if (_allocAreaOrder.Count == 0)
            {
                GD.PrintErr($"[ArenaOl] {_allocTitle}分配：没有任何可分配地区 → 退回通用决策面板");
                return false;
            }

            _allocRequest = req;
            _activationSelectionBusy = true;      // 决策期间本地模态（延后快照应用，避免重建打断点选）
            _activationTargetActive = false;      // 点多次、不是"点一下即完成"，用独立状态机
            _activationTargetSource = null;
            _activationTargetAbility = null;
            _pendingPlayCardUid = null;
            _pendingChoiceTargetRequest = null;   // 地区点击由 `RefreshOnlineAreaAllocation` 自己接管

            // ---- 提示窗：复用 `TargetSelectionWindow` 多选模式 ----
            // 【2026-10-30 三次用户口径】"遏制弹出的 UI 提示应该仿照 CAT1 的提示窗，和机动选择地区的 UI 类似"。
            // 于是**不再自造窗口**：`OpenMultiPick` + `SetMultiPick` 就是机动/取地区目标用的那个窗
            // （标题＋提示＋一个确认键，`SetBlocking(false)` 让点击穿透到场上）。
            // 分配动作仍然**只**在场上（左键 +1 / 右键 −1），窗内不放 ±。
            EnsureTargetWindow();
            if (_onlineTargetWindow == null || !GodotObject.IsInstanceValid(_onlineTargetWindow))
            {
                GD.PrintErr($"[ArenaOl] {_allocTitle}分配：提示窗加载失败 → 退回通用决策面板");
                _allocRequest = null;
                _activationSelectionBusy = false;
                return false;
            }
            _onlineTargetWindow.OnTargetPicked = null;
            _onlineTargetWindow.OnExtra = null;
            _onlineTargetWindow.OnCancelled = null;      // 强制流程：必须分配够才算完
            _onlineTargetWindow.OnMultiConfirmed = ConfirmOnlineAreaAllocation;
            _onlineTargetWindow.SetBlocking(false);      // 点击穿透到场上地区（与机动同款）
            _onlineTargetWindow.OpenMultiPick(AllocHintOf(req),
                showCancel: false, confirmLabel: _allocConfirmLabel, windowTitle: _allocTitle);
            _allocWindow = _onlineTargetWindow;

            RefreshOnlineAreaAllocation();
            GD.Print($"[ArenaOl] {_allocTitle}分配已开始（场上点选）：{Script.UI.PlayerSide.Name(req.PlayerId)}，"
                + $"{(isCurb ? "X" : "至多")}={req.Amount}{(isCurb ? "" : $"、至少 {_allocAmountMin}")}，候选地区 {_allocAreaOrder.Count} 个");
            return true;
        }

        /// <summary>
        /// 分配：确认上行（确认条的「确认分配」/「确认生成」）。
        /// 只在**达到下限**时有效（遏制＝恰好 X；`AreaAllocation`＝至少 `AmountMin`、至多 `Amount`）
        /// ——服务端仍会逐地区按上限钳制、不足则确定性补齐。
        /// </summary>
        private void ConfirmOnlineAreaAllocation()
        {
            var captured = _allocRequest;
            if (captured == null) return;
            int need = AllocNeed();
            if (AllocAssignedTotal() < need)
            {
                GD.Print($"[ArenaOl] {_allocTitle}分配：还没达到下限（{AllocAssignedTotal()}/{need}）→ 忽略确认");
                return;
            }
            var res = new Script.Net.ChoiceResult { RequestId = captured.RequestId, Cancelled = false };
            foreach (var uid in _allocAreaOrder)      // 按请求 OptionUids 顺序回包，便于服务端对照
            {
                int n = _allocAssigned.TryGetValue(uid, out var v) ? v : 0;
                if (n <= 0) continue;
                res.SelectedUids.Add(uid);
                res.SelectedAmounts.Add(n);
            }
            ClearOnlineAreaAllocation();
            ReplyChoice(res);
            GD.Print($"[ArenaOl] {_allocTitle}分配：确认 → 回包 {res.SelectedUids.Count} 个地区（合计 {res.SelectedAmounts.Count} 项）");
        }

        /// <summary>
        /// 本次要分配多少才允许确认：
        ///  · 遏制（`_allocAtMost == false`）＝`min(Amount, 各地区上限合计)`（**恰好** X 个）；
        ///  · `AreaAllocation`（至多）＝`AmountMin`（CQ014② ＝1：至少要生成 1 个，但不能超过 `Amount`）。
        /// 两种情形都被地区上限合计夹一次（候选容量不够时不能要求玩家做不到的事）。
        /// </summary>
        private int AllocNeed()
        {
            if (_allocRequest == null) return 0;
            int capTotal = AllocCapTotal();
            int want = _allocAtMost ? _allocAmountMin : _allocRequest.Amount;
            return System.Math.Min(System.Math.Max(want, 0), capTotal);
        }

        private int AllocCapTotal()
        {
            int total = 0;
            foreach (var uid in _allocAreaOrder) total += _allocCaps.TryGetValue(uid, out var c) ? c : 0;
            return total;
        }

        private int AllocAssignedTotal()
        {
            int total = 0;
            foreach (var uid in _allocAreaOrder) total += _allocAssigned.TryGetValue(uid, out var a) ? a : 0;
            return total;
        }

        /// <summary>遏制分配：刷新高亮 / 角标 / 确认条计数 / 确认可用性（每次 +1/−1 后调用）。</summary>
        private void RefreshOnlineAreaAllocation()
        {
            var req = _allocRequest;
            // 【2026-10-30 二次口径】分配动作**全在场上**：本方法只要求"有进行中的分配"，
            // 与确认条是否还在无关。旧实现在 `_onlineTargetWindow == null` 时整段不执行
            // ⇒ 高亮/角标/回调都不施加，表现正是用户报的"点地区完全无反馈"。
            if (req == null) return;

            int assigned = AllocAssignedTotal();
            int need = AllocNeed();

            // 只点地区、不点卡 ⇒ 卡合法集清空；地区合法集＝全部候选（点击走下面的自定义回调）
            _activationLegalCardUids.Clear();
            HighlightOnlineCouncilTargets(false);
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui != null && GodotObject.IsInstanceValid(ui) && ui.Instance != null) ui.SetTargetHighlight(false);
            }
            _activationLegalAreaUids.Clear();
            foreach (var uid in _allocAreaOrder) _activationLegalAreaUids.Add(uid);
            ApplyOnlineAreaHighlights();
            // `ApplyOnlineAreaHighlights` 会把左键接到"单点回包"上 ⇒ 这里覆盖成本流程自己的 +1/−1，
            // 并用 `SetSelected`(青框) 区分"已分配过"与"仅可选"(黄框)。
            if (_areaSlots != null)
                foreach (var slot in _areaSlots)
                {
                    if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                    bool candidate = _allocAreaOrder.Contains(slot.AreaUID);
                    int n = _allocAssigned.TryGetValue(slot.AreaUID, out var v) ? v : 0;
                    int cap = _allocCaps.TryGetValue(slot.AreaUID, out var c) ? c : 0;
                    slot.SetSelected(n > 0);
                    slot.SetPickBadge(n > 0 ? $"已{_allocVerb} {n}/{cap}" : null);
                    if (!candidate) { slot.OnAreaClicked = null; slot.OnAreaRightClicked = null; continue; }
                    string uid = slot.AreaUID;
                    slot.OnAreaClicked = _ => BumpAreaAllocation(uid, +1);
                    slot.OnAreaRightClicked = _ => BumpAreaAllocation(uid, -1);
                }

            // 【2026-10-30·三次口径】提示窗的标题（"已移除（n/X）"）与场上角标必须同步：
            // 场上点选、清空、快照重建三条路径都收敛到本函数，窗里永远显示当前真实进度。
            // 确认键只在**分配满 X** 时可用（服务端仍会按 `OptionMaxAmounts` 逐地区钳制）。
            if (_allocWindow != null && GodotObject.IsInstanceValid(_allocWindow))
                _allocWindow.SetMultiPick(
                    AllocHintOf(req),
                    $"请选择要{_allocVerb}{_allocObject}的地区：已{_allocVerb}（{assigned}/{need}）",
                    assigned >= need);
            GD.Print($"[ArenaOl] {_allocTitle}分配：{Script.UI.PlayerSide.Name(req.PlayerId)} 已{_allocVerb} {assigned}/{need}"
                + $"｜可点地区 {_allocAreaOrder.Count}");
        }

        /// <summary>
        /// 【2026-10-30·谁在分配】确认条的提示语**必须写明答者座位**（红方/蓝方）。
        /// 卡文口径：遏制 X 是由**被遏制者本人**选择移除自己哪些地区的势力标志（不是施术者代选）。
        /// 单机热座下同一个人操作两边，若不署名，玩家会以为"我在替自己移除"（用户实测的困惑点）。
        /// 【NP79】`AreaAllocation` 同样署名（生成的是**该玩家**的指示物），动作词/对象取服务端下发。
        /// </summary>
        private string AllocHintOf(Script.Net.ChoiceRequest req)
            => $"{Script.UI.PlayerSide.Name(req.PlayerId)} 的{_allocObject}：左键点击地区＝{_allocVerb} 1 个 · 右键＝撤销 1 个";

        /// <summary>遏制分配：某个地区 +1 / −1（钳制到"该地区上限"与"合计不超过 X"）。</summary>
        private void BumpAreaAllocation(string areaUid, int delta)
        {
            if (_allocRequest == null || string.IsNullOrEmpty(areaUid)) return;
            if (!_allocCaps.TryGetValue(areaUid, out var cap)) return;
            int cur = _allocAssigned.TryGetValue(areaUid, out var a) ? a : 0;
            int next = cur + delta;
            if (next < 0) next = 0;
            if (next > cap) next = cap;
            if (delta > 0)
            {
                int room = _allocRequest.Amount - AllocAssignedTotal();   // 还剩几个可分配
                if (room <= 0)
                {
                    GD.Print($"[ArenaOl] {_allocTitle}分配：已达上限 {_allocRequest.Amount} ⇒ 忽略继续加分配");
                    return;
                }
                if (next - cur > room) next = cur + room;
            }
            if (next == cur) return;
            _allocAssigned[areaUid] = next;
            RefreshOnlineAreaAllocation();
            GD.Print($"[ArenaOl] {_allocTitle}分配：地区 {areaUid} = {next}/{cap}（合计 {AllocAssignedTotal()}/{_allocRequest.Amount}）");
        }

        /// <summary>遏制分配收尾：清状态/角标/高亮/关窗/解除本地模态（回包前调用）。</summary>
        private void ClearOnlineAreaAllocation()
        {
            _allocRequest = null;
            _allocAreaOrder.Clear();
            _allocCaps.Clear();
            _allocAssigned.Clear();
            // 【2026-10-30·三次口径】提示窗是**复用单例**（`_onlineTargetWindow` 由 `EnsureTargetWindow` 懒建），
            // 这里只能隐藏 + 断回调，绝不能 QueueFree —— 否则后续机动/取目标再打开时会拿到已释放的引用。
            if (_allocWindow != null && GodotObject.IsInstanceValid(_allocWindow))
            {
                _allocWindow.OnMultiConfirmed = null;
                _allocWindow.OnCancelled = null;
                PopupTransition.Close(_allocWindow);
            }
            _allocWindow = null;
            if (_areaSlots != null)
                foreach (var slot in _areaSlots)
                    if (slot != null && GodotObject.IsInstanceValid(slot)) slot.SetPickBadge(null);
            ClearActivationTargetSelection();   // 清合法集/地区高亮/关窗/复位 `_activationSelectionBusy`
        }

        /// <summary>服务端选目标回包：把选中 UID 封成 `ChoiceResult` 上行（对齐单机选目标不可取消）。</summary>
        private void OnServerChoiceTargetPicked(string targetUid)
        {
            var req = _pendingChoiceTargetRequest;
            ClearActivationTargetSelection();
            _pendingChoiceTargetRequest = null;
            if (string.IsNullOrEmpty(targetUid) || req == null) return;
            ReplyChoice(new Script.Net.ChoiceResult
            {
                RequestId = req.RequestId,
                SelectedUid = targetUid,
                Cancelled = false,
            });
            GD.Print($"[ArenaOl] 触发选目标回包：{targetUid}");
        }

        /// <summary>
        /// 触发排序（**与单机 `TriggerOrderWindow` 同构**，2026-10-22 迁移）：单一列表 + 拖拽决定顺序 +
        /// 双击入堆叠 / 全部入堆叠 / 放弃剩余效果。联机专用窗口 `OnlineTriggerOrderWindow`（复用共享的
        /// `TriggerEntryUI`/`TriggerOrderRoot` 纯 View 组件，不改它们）。
        ///
        /// 逐次入堆叠会产生**多轮请求-响应**：同一 `OrderContextId` 复用同一窗口并刷新条目；上下文变化则重建窗口。
        /// **本轮请求的 OptionUids ＝ 服务端侧"当前全部剩余待排序触发"**，故收到同 ctx 请求即刷新窗口、
        /// 且证明排序未结束（绝不在本方法内关窗）。
        /// 回包：`SelectedIndices` = 本次入堆叠的条目下标顺序（**支持一次多个**，服务端按序逐条 `EnsureTargetThenPushAsync`）；
        /// "放弃剩余" = `Cancelled=true`。
        /// 窗口的自动关闭由窗口内部"列表为空"判定触发（静默关闭、不回包）；
        /// 若窗口已被静默关闭而服务端仍下发同 ctx 请求，本方法"窗口为空则新建"分支会**重新弹出**并刷新（防御兜底）。
        /// </summary>
        private bool OpenOnlineTriggerOrderWindow(Script.Net.ChoiceRequest req)
        {
            string ctx = req.OrderContextId ?? "";
            if (_onlineTriggerOrderWindow != null && GodotObject.IsInstanceValid(_onlineTriggerOrderWindow)
                && !string.Equals(_triggerOrderContextId, ctx, StringComparison.Ordinal))
            {
                _onlineTriggerOrderWindow.CloseAndFree();   // 新的排序轮次（如换 owner）→ 重建窗口
                _onlineTriggerOrderWindow = null;
                _onlineTriggerOrderCurrentRequest = null;
            }
            // 【关键·不可在此关窗】收到同 OrderContextId 的排序请求，恰恰**证明整轮排序尚未结束**
            // （服务端"逐次入堆叠"会对同一 owner 复用同一 ctx 连发多轮请求，每轮 OptionUids = 服务器侧
            //  **当前全部剩余待排序触发**）。故此处只允许走下方 OpenOrUpdate 刷新窗口，**绝不能**关窗——
            //  否则「第一张进入堆叠」后（尤其该触发需选目标、服务端 await 选目标后才移除并下发下一轮）
            //  会把"还有剩余触发的正常下一轮请求"误判为"排序已结束"而误关窗、误弃后续触发。
            // 【重开兜底】若窗口此前已被"双框全空"静默关闭（`_onlineTriggerOrderWindow == null`），
            // 本分支会走下方"窗口为空 → 新建 + OpenOrUpdate(Popup)"重新弹出并刷新剩余条目。
            if (_onlineTriggerOrderWindow == null || !GodotObject.IsInstanceValid(_onlineTriggerOrderWindow))
            {
                _triggerOrderContextId = ctx;
                _onlineTriggerOrderWindow = LoadWindowScene<OnlineTriggerOrderWindow>(
                    ref _triggerOrderWindowScene, "res://Scenes/Net/OnlineTriggerOrderWindow.tscn");
                if (_onlineTriggerOrderWindow == null)
                {
                    GD.PrintErr("[ArenaOl] OnlineTriggerOrderWindow.tscn 加载失败，退回通用决策面板");
                    return false;
                }
                AddChild(_onlineTriggerOrderWindow);
                // 回包必须用「当前这一轮」的 RequestId（同 ctx 会连发多轮请求，各轮 RequestId 不同；
                // 若沿用首轮捕获的 id，后续轮的入堆叠/完成回包会挂到已完成的旧请求上 → 服务端收不到，卡死）。
                _onlineTriggerOrderWindow.OnSubmitIndices = indices =>
                {
                    var current = _onlineTriggerOrderCurrentRequest;
                    if (current == null) { GD.PrintErr("[ArenaOl] 触发排序入堆叠回包：无当前请求，丢弃"); return; }
                    var res = new Script.Net.ChoiceResult
                    {
                        RequestId = current.RequestId,
                        Cancelled = false,
                    };
                    if (indices != null) res.SelectedIndices.AddRange(indices);
                    ReplyChoice(res);
                    GD.Print($"[ArenaOl] 触发排序入堆叠已回包：{res.SelectedIndices.Count} 个（顺序 {string.Join(",", res.SelectedIndices)}）");
                };
                _onlineTriggerOrderWindow.OnDone = () =>
                {
                    var current = _onlineTriggerOrderCurrentRequest;
                    if (current != null)
                    {
                        ReplyChoice(new Script.Net.ChoiceResult
                        {
                            RequestId = current.RequestId,
                            Cancelled = true,
                        });
                    }
                    GD.Print("[ArenaOl] 触发排序完成（放弃剩余）已回包");
                    // 对齐单机 Done 关闭窗口：本轮排序结束（若还有其它 owner，服务端会下发新的上下文 id 开新窗口）
                    if (_onlineTriggerOrderWindow != null && GodotObject.IsInstanceValid(_onlineTriggerOrderWindow))
                        _onlineTriggerOrderWindow.CloseAndFree();
                    _onlineTriggerOrderWindow = null;
                    _onlineTriggerOrderCurrentRequest = null;
                    _activationSelectionBusy = false;
                };
            }

            // 记录本轮请求：供 OnSubmitIndices / OnDone 回包使用正确的 RequestId。
            _onlineTriggerOrderCurrentRequest = req;
            WebDiagnostics.Mark("trigger.open", req.RequestId);
            _onlineTriggerOrderWindow.OpenOrUpdate(ctx, req.PlayerId, BuildOnlineTriggerEntries(req));
            WebDiagnostics.Mark("trigger.ready", req.RequestId);
            _activationSelectionBusy = true;   // 决策期间本地模态（并延后快照应用，避免重建打断窗口）
            GD.Print($"[ArenaOl] 触发排序窗口已打开/刷新（ctx={ctx}，条目 {(req.OptionUids?.Count ?? 0)} 个）");
            return true;
        }

        /// <summary>把排序请求的候选转成窗口条目（名称/效果文本/强制标记来自请求，卡图由来源卡模板解析）。</summary>
        private List<OnlineTriggerEntry> BuildOnlineTriggerEntries(Script.Net.ChoiceRequest req)
        {
            var list = new List<OnlineTriggerEntry>();
            var uids = req.OptionUids ?? new List<string>();
            for (int i = 0; i < uids.Count; i++)
            {
                string uid = uids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                string name = (req.OptionLabels != null && i < req.OptionLabels.Count) ? req.OptionLabels[i] : null;
                if (string.IsNullOrEmpty(name)) name = ResolveChoiceLabel(uid);
                string text = (req.OptionTexts != null && i < req.OptionTexts.Count) ? req.OptionTexts[i] : "";
                bool mandatory = req.OptionForced != null && i < req.OptionForced.Count && req.OptionForced[i];
                var template = ResolvePreviewTemplateByUid(uid);
                string artPath = ResolveSourceArtPathByUid(uid);
                // 【2026-11-11·地区赢取触发】排序请求给的是**实例 UID**（inst_N），且
                // `_activationSelectionBusy` 会延后快照应用 ⇒ 客户端投影可能一时查不到地区模板。
                // 模板解析若已拿到任意卡种，就让 `ForTemplate` 补最后一层（地区/秘社都取卡表精确路径）。
                if (string.IsNullOrEmpty(artPath))
                    artPath = CardArtPath.ForTemplate(template, uid);
                list.Add(new OnlineTriggerEntry
                {
                    OptionKey = uid,
                    Name = name,
                    EffectText = text,
                    Mandatory = mandatory,
                    SourceTemplate = template,
                    // 【2026-10-20】秘社来源在客户端同样是 `PlayerTemplate == null`，
                    // 只传模板 ⇒ 排序窗这一行没有卡图。卡图路径在这里算好一并传下去。
                    SourceArtPath = artPath,
                });
            }
            return list;
        }

        /// <summary>
        /// 【2026-11-07·G6】按 UID 取**任意卡种**的模板（玩家卡 / 秘社卡 / 地区卡），供触发排序窗的
        /// 卡图与悬浮整卡浮层使用。取不到返回 null（条目只显示文字，也不弹浮层）。
        ///
        /// 原实现只返回 `PlayerTemplate` ⇒ 秘社/地区来源的触发永远 `SourceTemplate == null`，
        /// 而本作的触发大多来自秘社卡 ⇒ 用户真机"看不到整卡浮层"（浮层根本就没被请求过）。
        /// </summary>
        private Script.Data.Cards.BaseCardData ResolvePreviewTemplateByUid(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            var inst = _matchClient?.ClientCardManager?.GetInstance(uid) ?? FindInstanceInAllZones(uid);
            if (inst != null)
            {
                if (inst.PlayerTemplate != null) return inst.PlayerTemplate;
                if (inst.CouncilTemplate != null) return inst.CouncilTemplate;
                if (inst.AreaTemplate != null) return inst.AreaTemplate;
            }
            // 地区卡实例不在 ZoneManager 的桶里（独立 AreaManager 投影）
            var area = _matchClient?.ClientAreaManager?.GetOrderedAreaInstances()?.Find(a => a != null && a.UID == uid);
            if (area?.AreaTemplate != null) return area.AreaTemplate;
            // 【2026-11-11·地区赢取触发】该触发在赢取流程第 5 步（`ResolveAreaWon` 之后）才收集，
            // 旧地区已被 `UnregisterArea` 注销 ⇒ 上面查不到；但分数区仍画着它的 `AreaCardUI`，
            // `_areaCardUIMap` 的键正是实例 UID ⇒ 从这里取模板，悬浮整卡浮层才有内容。
            if (_areaCardUIMap.TryGetValue(uid, out var areaUi) && areaUi != null
                && GodotObject.IsInstanceValid(areaUi) && areaUi.Data != null) return areaUi.Data;
            return null;
        }

        /// <summary>
        /// 【2026-10-20】按 UID 取来源卡的**卡图路径**（秘社/玩家统一口径，见 `CardArtPath`）。
        /// 与 `ResolvePlayerTemplateByUid` 分开的原因是：秘社卡 `PlayerTemplate` 恒为 null，
        /// 但 `CouncilTemplate.CardImagePath` 是现成的完整路径，直接用即可。
        /// </summary>
        private string ResolveSourceArtPathByUid(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            var inst = _matchClient?.ClientCardManager?.GetInstance(uid) ?? FindInstanceInAllZones(uid);
            string path = CardArtPath.ForInstance(inst);
            if (!string.IsNullOrEmpty(path)) return path;
            // 【2026-11-11·地区赢取触发卡图】排序请求的 `OptionUids` = 触发来源卡的 UID
            // （TurnManager 里 `t.Source?.UID`）。地区卡实例**不在 ZoneManager 的桶里**，
            // 只在独立的 AreaManager 投影中 ⇒ 上面恒取不到 ⇒ 排序窗里"地区赢取触发"
            // 永远只有一行文字、没有地区卡图。与 `ResolvePreviewTemplateByUid` 同款补查一次
            // 地区投影，取卡表 `AreaCardData.CardImagePath`（地区卡图不按 UID 前缀归档）。
            var area = _matchClient?.ClientAreaManager?.GetOrderedAreaInstances()?.Find(a => a != null && a.UID == uid);
            if (area?.AreaTemplate != null) return CardArtPath.ForArea(area.AreaTemplate);
            // ② 分数区那份地区卡 UI：地区赢取触发发生在 `UnregisterArea` 之后，场上投影已无此卡，
            //    但计分区仍画着它，`_areaCardUIMap[实例 UID]` 持有 `AreaCardData`（含精确卡图路径）。
            if (_areaCardUIMap.TryGetValue(uid, out var areaUi) && areaUi != null
                && GodotObject.IsInstanceValid(areaUi))
            {
                string byUi = CardArtPath.ForArea(areaUi.Data);
                if (!string.IsNullOrEmpty(byUi)) return byUi;
            }
            // ③ 只剩模板 UID（如旧快照/单机排序窗）：地区卡图文件名恒＝UID，按 `DQ` 前缀拼。
            return CardArtPath.ForAreaUid(uid);
        }

        /// <summary>该 UID 是否为本局已知的地区（用于把 SelectTarget 的候选分流成"地区目标"）。</summary>
        private bool IsKnownAreaUid(string uid)
        {
            if (string.IsNullOrEmpty(uid) || _areaSlots == null) return false;
            foreach (var slot in _areaSlots)
                if (slot != null && GodotObject.IsInstanceValid(slot) && slot.AreaUID == uid) return true;
            return false;
        }

        /// <summary>
        /// 高亮"可被选为目标的地区槽位"（对齐单机 `TriggerInteractionCoordinator.RequestTargetSelection` 的
        /// `_targetIsArea` 分支）：`SetHighlight(true)` + `IsTargetSelectable = true` + `OnAreaClicked` 回调；
        /// 点击由 `AreaSlot._GuiInput` 在 `IsTargetSelectable` 时触发（单机同款公开 API，只读复用不改其类）。
        /// </summary>
        private void ApplyOnlineAreaHighlights()
        {
            if (_areaSlots == null) return;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                bool selectable = _activationLegalAreaUids.Contains(slot.AreaUID);
                slot.IsTargetSelectable = selectable;
                slot.SetHighlight(selectable);
                // 【2026-10-19 修复·JC085】地区点击统一走 `OnAreaTargetPicked`（据上下文分发）：
                // 服务端下发 → 回 ChoiceResult；本地发起（墓地行动选地区）→ 上行 PlayCard。
                slot.OnAreaClicked = selectable ? new Action<string>(OnAreaTargetPicked) : null;
            }
        }

        /// <summary>
        /// 地区槽位点击的统一入口：按"谁发起了这轮地区选择"分发。
        ///  · 服务端下发（`_pendingChoiceTargetRequest` 非空）→ 回 `ChoiceResult`；
        ///  · 本地发起·墓地行动（`_pendingGraveyardPlayUid` 非空）→ 上行 `PlayCard(cardUid, areaUid, "")`（JC085）。
        /// </summary>
        private void OnAreaTargetPicked(string areaUid)
        {
            if (_choosingHandArea != null) { FinishHandArea(areaUid); return; }
            // 服务端下发
            if (_pendingChoiceTargetRequest != null)
            {
                OnServerChoiceTargetPicked(areaUid);
                return;
            }
            // 本地发起·打出需要选地区（JC127「选择目标地区」）：点地区＝定下打出目标，直接上行 PlayCard
            if (!string.IsNullOrEmpty(_pendingLocalPlayAreaCardUid))
            {
                if (!_activationLegalAreaUids.Contains(areaUid)) return;
                var pUid = _pendingLocalPlayAreaCardUid;
                var pName = _matchClient?.ClientCardManager?.GetInstance(pUid)?.PlayerTemplate?.CardName;
                var cardTargetUid = _pendingLocalPlayAreaTargetCardUid;
                ClearActivationTargetSelection();
                _matchClient?.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard, pUid, areaUid, cardTargetUid ?? "");
                GD.Print($"[ArenaOl] 打出选地区：上行 PlayCard {pName} → 地区 {areaUid}");
                return;
            }
            // 本地发起·墓地行动（JC085）：从墓地正面打出到所选地区
            if (!string.IsNullOrEmpty(_pendingGraveyardPlayUid))
            {
                var gUid = _pendingGraveyardPlayUid;
                var gTmpl = _matchClient?.ClientCardManager?.GetInstance(gUid)?.PlayerTemplate;
                ClearActivationTargetSelection();
                if (string.IsNullOrEmpty(areaUid)) return;
                _matchClient?.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard, gUid, areaUid, "");
                GD.Print($"[ArenaOl] 墓地行动：上行 PlayCard（从墓地正面打出）{gTmpl?.CardName} → 地区 {areaUid}");
                return;
            }
            // 其余本地发起（防御：地区目标走既有点选路径）
            OnActivationTargetPicked(areaUid);
        }

        /// <summary>清除地区槽位的高亮/可选状态（选目标结束或取消时调用）。</summary>
        private void ClearOnlineAreaHighlights()
        {
            if (_areaSlots == null) return;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                slot.IsTargetSelectable = false;
                slot.SetHighlight(false);
                slot.SetSelected(false);
                slot.SetPickBadge(null);   // 【2026-10-27·遏制X】计数角标一并清（否则下一轮残留"已移除 n"）
                slot.OnAreaClicked = null;
                // 【2026-09·JC021】右键回调也要清（否则窗口复用/收尾后残留旧回调）
                slot.OnAreaRightClicked = null;
            }
        }

        /// <summary>【2026-09·JC051 用户口径】联机卡 UI 的**统一 Setup 收口**：先注入客户端投影
        /// `PlayerManager`（卡面势力走 `AreaStatsCalculator.ValueOf`，与地区合计逐卡同函数），再 `Setup`。
        /// 只为避免"某条创建路径漏注入"（本会话反复踩过同类漏口）。</summary>
        private CardUI SetupCardUI(CardUI ui, CardInstance inst, int? costMod = null)
        {
            ui?.SetStatsDependencies(_matchClient?.ClientPlayerManager);
            // 【JZ-F03·2026-11-24】墓地打出源判据注入（委托在**事件发生时**求值，投影刷新后自动跟上）
            if (ui != null) ui.GraveyardPlayAuthorizer = IsGraveyardPlaySource;
            // Bind once with the projected cost and the viewer's actual face.
            ui?.SetupProjected(inst, costMod, inst != null && CardFaceRule.IsFaceUp(inst, _viewSeat));
            // 【转变·2026-11-09】转变后的那一面**倒过来**（180°）。标记只在实例上（`IsTransformed`），
            // 排版 `CardLayoutHelper` 按标记合成角度（与横置 90° 叠加）。单一收口＝本方法。
            if (ui != null && inst != null) ui.SetInverted(inst.IsTransformed);
            ApplyCardBadgesIfOnField(ui, inst);
            // 【2026-11-27·用户口径】身份标（附属/封印）也在这一处刷新：翻面/回正面都会走本方法，
            // 靠 `RebuildAttachmentsAndSeals` 打标的话，"只更新一张卡"的路径不会重排 ⇒ 角标残留。
            CardRoleMarker.ApplyFor(inst, ui);
            return ui;
        }

        /// <summary>
        /// 【2026-10-29 用户口径】场上卡（争夺区角色 / 附属 / 封印）挂两类角标：
        ///  · 卡片中段：`封印区×N` / `附属区×N`（横排左对齐胶囊，与地区内「附属/封印」同款但换色）；
        ///  · 右下角：**指示物数量**（`时间标志×1`）—— 原来这里放的是封/附，现在让位给指示物。
        /// 手牌/牌库/墓地/资产/堆叠不挂（那些区域的卡不出示区域关系，且会被相邻卡压住看不见）。
        /// 秘社卡不走本方法（`RebuildCouncils` 里单独调）；宿主数量变化由 `RefreshHostBadge` 复算。
        /// </summary>
        private static void ApplyCardBadgesIfOnField(Control host, CardInstance inst)
        {
            if (host == null || inst == null) return;
            switch (inst.CurrentZone)
            {
                case CardZone.AreaZone:
                case CardZone.AttachedZone:
                case CardZone.SealedZone:
                    CardBadges.ApplyFor(host, inst);
                    break;
            }
        }

        /// <summary>按实例找已渲染的 CardUI（清分配显示/命中判定用）。</summary>
        /// <summary>【2026-09 修复·A101】联机卡 UI 的**统一登记收口**：写入 `_cardUIMap` 的同时**幂等订阅**双击激活。
        /// 原先有 6 处 `_cardUIMap[inst.UID] = ui;`，但只有 3 处顺手订阅了 `AttachmentDoubleClicked`
        /// ⇒ 经其余路径建出的卡 UI **双击无任何接收者**（`EmitSignal` 静默丢弃、零日志）＝用户实测
        /// "JC053 有高亮、双击完全没有反馈"（与单机侧 A89 同一类缺陷：订阅必须挂"唯一收口"）。</summary>
        private void RegisterOnlineCardUI(CardInstance inst, CardUI ui)
        {
            if (inst == null || ui == null) return;
            _cardUIMap[inst.UID] = ui;
            ui.ChoiceChanged = PublishChoice;
            ui.AttachmentDoubleClicked -= OnAttachmentDoubleClicked;   // 幂等：防重复订阅
            ui.AttachmentDoubleClicked += OnAttachmentDoubleClicked;
            ui.OpenCovertAction = TryOpenCovertAction;
            ui.PaidRevealDenied = ShowPaidRevealDenied;
            ui.CovertRevealRequested -= OnCovertRevealRequested;
            ui.CovertRevealRequested += OnCovertRevealRequested;
            // 【2026-10·JC085】墓地行动双击订阅（同一收口点，幂等）。
            ui.GraveyardPlayRequested -= OnGraveyardPlayRequested;
            ui.GraveyardPlayRequested += OnGraveyardPlayRequested;
        }

        /// <summary>
        /// 【2026-11-04·M1】墓地卡登记：写 `_graveyardCardUIMap` + 幂等订阅"墓地行动"双击。
        ///
        /// 为什么不复用 `RegisterOnlineCardUI`：见 `_graveyardCardUIMap` 的注释
        /// （塞进主表会让 `SyncSmoothTargets` 把整堆墓地卡锁到同一点）。
        ///
        /// 🔴 顺带修掉一个既有缺口：`RebuildGraveyardInto` 原先**没有任何登记动作**，而
        /// `GraveyardPlayRequested` 全仓只有 `RegisterOnlineCardUI` 一处订阅 ⇒ 墓地里那张卡
        /// （JC085「墓地行动」）**直接双击是静默无响应的**（EmitSignal 没有接收者，零日志）。
        /// 浮层列表那条路（`OnPileMemberActivated`）是直接调方法，所以此前"从面板点进去能用、
        /// 直接双击墓地卡不能用" —— 两者表现不一致，根因就在这。
        /// </summary>
        private void RegisterGraveyardCardUI(CardInstance inst, CardUI ui)
        {
            if (inst == null || ui == null) return;
            _graveyardCardUIMap[inst.UID] = ui;
            ui.GraveyardPlayRequested -= OnGraveyardPlayRequested;   // 幂等：防重复订阅
            ui.GraveyardPlayRequested += OnGraveyardPlayRequested;
            ui.AttachmentDoubleClicked -= OnAttachmentDoubleClicked;
            ui.AttachmentDoubleClicked += OnAttachmentDoubleClicked;
        }

        private CardUI FindCardUiByUid(string uid)
        {
            return _cardUIMap.TryGetValue(uid, out var ui) && ui != null && GodotObject.IsInstanceValid(ui) ? ui : null;
        }

        /// <summary>
        /// 【测试观测·2026-10-29】已登记实例的卡 UI 快照（只读）。
        ///
        /// 为什么测试要用它而不是 `FindChildren`：实测 `Descendants&lt;CardUI&gt;(arena)` 只能拿到
        /// 手牌那 6 个，争夺区的 12 张**一个都拿不到**（216 个 CardUI 里 210 个 `Instance == null`，
        /// 是未绑实例的模板/占位节点）。而"这张场上的卡到底有没有 UI、能不能点亮"只有登记表说了算
        /// —— `RegisterOnlineCardUI` 是 `_cardUIMap` 的唯一写入收口。
        /// 生产代码**不读**这个成员。
        /// </summary>
        internal System.Collections.Generic.IReadOnlyDictionary<string, CardUI> CardUIsForTest => _cardUIMap;

        /// <summary>
        /// 【测试观测·2026-10-30】当前渲染视角座位（只读）。生产代码不读它。
        /// 用途：`OnClientChoiceRequest` 的"答者 ≠ 视角 ⇒ 自动切视角"必须能被断言——
        /// 这条规则坏了的表现就是"对手的手牌被摊给发动方挑"（JC034 / 遏制用户实测），
        /// 而 headless 里没有鼠标，只能核对视角座位这个运行时事实。
        /// </summary>
        internal int ViewSeatForTest => _viewSeat;

        /// <summary>
        /// 【测试观测·2026-10-30】"窗口开在了非答者视角下"的累计次数（只读）。
        /// 本地双座位热座里这个数必须**恒为 0**：一旦 >0 就说明有人看到/点了别人的牌
        /// （JC034「令目标对手弃一张手牌」与遏制分配用户实测就是这个形状）。
        /// </summary>
        internal int ChoiceSeatMismatchCount { get; private set; }

        /// <summary>【测试观测口】当前遏制分配明细窗（null＝没有进行中的遏制分配）。</summary>
        internal TargetSelectionWindow CurbWindowForTest => _allocWindow;

        /// <summary>【测试观测口】本次遏制要移除的总数 X（已按各地区上限合计夹过）。</summary>
        internal int CurbNeedForTest => AllocNeed();
        /// <summary>【测试观测口】当前已分配总数。</summary>
        internal int CurbAssignedTotalForTest => AllocAssignedTotal();
        /// <summary>【测试观测口】某地区当前已分配个数（0＝未分配）。</summary>
        internal int CurbAssignedOfForTest(string areaUid)
            => _allocAssigned.TryGetValue(areaUid, out var v) ? v : 0;
        /// <summary>【测试观测口】候选地区顺序（与请求 `OptionUids` 同序）。</summary>
        internal System.Collections.Generic.IReadOnlyList<string> CurbAreaOrderForTest => _allocAreaOrder;

        /// <summary>【测试观测口】遏制命中探针：与 `_Input` 里遏制分支**同一条**命中链路
        /// （先整槽矩形 `PickLegalActivationAreaAt`，再退回两侧玩家区 `FindTargetAreaUidAt`）。
        /// 用来把"点不到"拆成两半：命中为空＝坐标/布局问题；命中非空但点不动＝输入分发问题。</summary>
        internal string CurbHitProbeForTest(Vector2 globalPos)
        {
            string a = PickLegalActivationAreaAt(globalPos);
            if (string.IsNullOrEmpty(a)) a = FindTargetAreaUidAt(globalPos);
            return a;
        }

        /// <summary>【测试观测口】按地区 UID 取地区槽位（`_areaSlots` 是唯一真源；`Descendants` 取不到）。</summary>
        internal AreaSlot AreaSlotForTest(string areaUid)
        {
            if (_areaSlots == null || string.IsNullOrEmpty(areaUid)) return null;
            foreach (var s in _areaSlots)
                if (s != null && GodotObject.IsInstanceValid(s) && s.AreaUID == areaUid) return s;
            return null;
        }

        /// <summary>【测试观测口·GUI 注入】场上卡命中探针：与 `_Input` 里"点场上卡选目标/分配伤害"分支
        /// **同一条**命中链路 `PickFieldCardAt`。用来把"点不到"拆成两半：命中为空＝坐标/布局问题；
        /// 命中非空但点不动＝输入分发问题。生产代码不读它。</summary>
        internal string FieldCardHitProbeForTest(Vector2 globalPos)
        {
            var hit = PickFieldCardAt(globalPos);
            return hit?.Instance != null ? hit.Instance.UID : null;
        }

        /// <summary>【测试观测口·GUI 注入】合法激活目标命中探针：与 `_Input` 里"激活拖拽落点"分支
        /// **同一条**命中链路 `PickLegalActivationTargetAt`（只认 `_activationLegalCardUids`）。
        /// 生产代码不读它。</summary>
        internal string LegalActivationTargetHitProbeForTest(Vector2 globalPos)
            => PickLegalActivationTargetAt(globalPos);

        /// <summary>【测试观测口·GUI 注入】按卡 UID 取卡 UI 节点（命中探针 / 坐标来源）。
        /// `_cardUIMap` 是唯一真源；`Descendants&lt;CardUI&gt;` 拿不到争夺区的卡（见 `CardUIsForTest` 注释）。</summary>
        internal CardUI CardUIForTest(string uid)
            => _cardUIMap.TryGetValue(uid, out var ui) ? ui : null;

        /// <summary>【测试观测口·WM045】该组洗混**已抓取的"洗混前槽位"个数**
        /// （0 ＝没抓 ⇒ 动画会从洗后的新排列起播，正是用户报障的形态）。生产代码不读它。</summary>
        internal int FrozenCovertShuffleSlotsForTest(string areaUid, int controllerId)
        {
            int best = 0;
            foreach (var pending in _covertShuffles)
                if (pending.Snap.AreaUid == areaUid && pending.Snap.ControllerId == controllerId
                    && pending.From.Count > best)
                    best = pending.From.Count;
            return best;
        }

        /// <summary>
        /// 【测试观测口·WM045】洗混快照**已应用、匿名动画尚未起播**这一刻，本组每张卡的呈现态。
        ///
        /// 这正是用户探针观测到的窗口（工单原话："客户端探针在匿名牌背聚拢前已观测到洗后的排列"）。
        /// 记的是 `CardUI.Visible`（节点自身的显示位，不含父链），因为重建后的节点可能还压在
        /// 淡入/布局的父级里 ⇒ `IsVisibleInTree()` 在两种实现下都为 false，没有判别力。
        /// 值为 true ＝ 玩家此刻已经能看见这张牌站在**洗后的新槽位**上（缺陷形态）。
        /// 生产代码不读它；测试用它在**同一帧内**取值，不依赖任何逐帧采样时机。
        /// </summary>
        internal IReadOnlyDictionary<string, bool> CovertShuffleAppliedVisibleForTest { get; private set; }

        /// <summary>【WM010·2026-11-30·测试观测口】客户端投影是否认为这张计划此刻可推进
        /// （＝服务端 `TurnManager.CanAdvancePlan` 的结论）。生产代码不读它。</summary>
        internal bool AdvancePlanEligibleForTest(string uid)
            => !string.IsNullOrEmpty(uid) && ClientLegalityView?.AdvancePlanUids?.Contains(uid) == true;

        /// <summary>【测试观测口】客户端投影里"可推进计划"的条数（-1 ＝客户端连投影都没收到）。</summary>
        internal int AdvancePlanEligibilityCountForTest
            => ClientLegalityView?.AdvancePlanUids?.Count ?? -1;

        /// <summary>【测试观测口·S01】计划手势二选一窗（未弹出为 null）。</summary>
        internal AssetGestureChoiceWindow PlanGestureWindowForTest => _planGestureWindow;

        /// <summary>【测试观测口·S01】该卡此刻可发动的激活类能力条数（读服务端投影结论）。</summary>
        internal int ActivatableAbilityCountForTest(string uid)
        {
            var view = ClientLegalityView;
            if (view?.ActivationAbilities == null) return -1;
            int n = 0;
            foreach (var a in view.ActivationAbilities)
                if (a != null && a.SourceUid == uid && a.Activatable) n++;
            return n;
        }

        /// <summary>【测试观测口·FIX07】某座位的牌库面板（悬浮看顶牌的唯一入口）。
        /// 与生产代码同走 `DeckZoneOf`（含镜像），避免测试自己判 `ViewMirrored`。</summary>
        internal OnlineDeckZone DeckZoneForTest(int seat) => DeckZoneOf(seat);

        /// <summary>【测试观测·2026-11-06·A6】按 UID 在**四张登记表**里找节点（墓地/秘社/地区卡不在 `_cardUIMap`）。
        /// 与生产代码 `FindUiByKey` 同一入口，避免测试自己再写一份 if-else 链。生产代码不读它。</summary>
        internal Control AnyCardUIForTest(string uid) => FindUiByKey(uid);

        /// <summary>
        /// 【7-1】四张 UI 映射里指向**无效节点**的条目数（健康值恒为 0）。
        ///
        /// 为什么它是分区化的关键守门：改造前每份快照 `ClearAllUI` 把四张表全清，任何"销毁节点忘了摘映射"
        /// 的路径都被自动掩盖。分区化之后没有那道兜底 ⇒ 每一条销毁卡节点的路径都必须自己摘，
        /// 而这类遗漏**不会有任何报错**（`ApplyAll` / `SyncSmoothTargets` 拿到无效节点会静默跳过），
        /// 表现是"某张卡不再跟着排版走 / 不再有动画"。
        ///
        /// 静态检查管不到（销毁点分散在 8 处），所以用运行时断言：跑一串操作，每步查一次。
        /// 注意 `QueueFree` 是**延迟释放**，当帧仍 `IsInstanceValid` ⇒ 必须泵过一帧再断言。
        /// </summary>
        internal int InvalidMapEntriesForTest
        {
            get
            {
                int bad = CountInvalid(_cardUIMap) + CountInvalid(_graveyardCardUIMap)
                          + CountInvalid(_councilCardUIMap) + CountInvalid(_areaCardUIMap);
                return bad;

                static int CountInvalid<T>(Dictionary<string, T> map) where T : Node
                {
                    if (map == null) return 0;
                    int n = 0;
                    foreach (var kv in map)
                        if (kv.Value == null || !GodotObject.IsInstanceValid(kv.Value)) n++;
                    return n;
                }
            }
        }

        /// <summary>【测试观测·2026-11-06·A1】最近一次应用快照时识别出的**抽牌起点**条数。
        /// 0 且牌库确实减少了 ⇒ 抽牌判据/锚点没命中。生产代码不读它。</summary>
        internal int LastDrawOriginsForTest => _lastDrawOrigins;

        // ==================== 【7-1·第二批】渲染结果观测（供 PartialRebuildTests 比对分区 / 全量） ====================

        /// <summary>
        /// 地区槽位指纹：数量 / 顺序 / 每个槽位的地区 UID / 两行统计（可见性 + 文案）。
        ///
        /// 复用槽位后，统计仍须与全量重建一致。
        /// </summary>
        internal string AreaSlotsFingerprintForTest
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                foreach (var slot in _areaSlots)
                {
                    if (slot == null || !GodotObject.IsInstanceValid(slot)) { sb.Append("<dead>;"); continue; }
                    sb.Append(slot.Name).Append(':').Append(slot.AreaUID).Append(':')
                      .Append(slot.StatsTextForTest).Append(';');
                }
                return sb.ToString();
            }
        }

        /// <summary>
        /// UI 树上**所有**卡节点的指纹（按节点遍历，不按 uid 查表）。
        ///
        /// 与 `CardUIForTest` 的本质区别：**重复挂载**（同一个 uid 两个节点）在"按 uid 查表"时完全看不见，
        /// 而这正是"附件分区自清失效"的唯一表现（上游全跳过、本分区单独重放 ⇒ 上一批附件节点没人清）。
        ///
        /// 🔴 路径**不用 `GetPath()`**：Godot 会给未命名的动态节点自动起名 `@Control@3601`（后缀是实例 ID），
        /// 每轮重建都不同 ⇒ 指纹永远对不上。这里用"父链上的显式节点名 + 自动名节点的兄弟下标"：
        /// 显式名（`AreaSlot_3` / `CardContainer` / `HandContainer`）稳定，动态卡节点之间的相对位置也稳定。
        ///
        /// 刻意跳过堆叠容器：`StackEntryUI` 自带 S7 的差异淡入与延长淡出，两次采样之间可能多出一个
        /// 正在淡出的旧条目 —— 那是**预期的**中间态，不该被当成状态漂移。
        /// </summary>
        internal string AllCardNodeFingerprintForTest
        {
            get
            {
                var lines = new System.Collections.Generic.List<string>();
                CollectCards(this, "");
                lines.Sort(StringComparer.Ordinal);
                return string.Join("\n", lines);

                void CollectCards(Node node, string path)
                {
                    if (node == null) return;
                    int autoIdx = 0;
                    foreach (Node child in node.GetChildren())
                    {
                        if (child == _stackContainer) continue;   // 见注释：堆叠的淡出中间态不算漂移
                        // 防御：`QueueFree` 之后同帧内节点仍在树上、`IsInstanceValid` 仍为 true，
                        // 但它已经不算"当前 UI 状态"了（headless 手泵帧根本不执行删除队列）。
                        if (GodotObject.IsInstanceValid(child) && child.IsQueuedForDeletion()) continue;
                        string name = child.Name.ToString();
                        // 同一排卡的第一个实例可能叫 CardUI，也可能因旧节点尚未释放而带 @。
                        // 按兄弟顺序比较所有卡，保留父路径、UID 和实际顺序。
                        // 同名地区牌由 Godot 自动改名，分数区按实际排列和实例 UID 对比。
                        bool scoredArea = child is AreaCardUI && (node == _scoreContainer1 || node == _scoreContainer2);
                        string seg = (child is CardUI || scoredArea || string.IsNullOrEmpty(name) || name.StartsWith("@", StringComparison.Ordinal))
                            ? "#" + autoIdx++
                            : name;
                        string childPath = path + "/" + seg;
                        if (child is CardUI || child is AreaCardUI || child is CouncilCardUI)
                        {
                            var c = (Control)child;
                            var m = c.Modulate;
                            string uid = child is CardUI cu ? (cu.Instance?.UID ?? "-")
                                       : scoredArea ? ((AreaCardUI)child).InstanceUid
                                       : child is CouncilCardUI cc ? (cc.Instance?.UID ?? "-")
                                       : "-";
                            lines.Add($"{childPath}|{uid}|{(c.Visible ? 1 : 0)}|{c.Rotation.ToString("F2")}"
                                      + $"|{m.R.ToString("F2")}/{m.G.ToString("F2")}/{m.B.ToString("F2")}");
                        }
                        CollectCards(child, childPath);
                    }
                }
            }
        }

        /// <summary>世界牌堆数量（`WorldDeckZone` 只画 min(count,20) 张卡背 ⇒ 20 以上时节点指纹看不出变化）。</summary>
        internal int WorldDeckCountForTest => _worldDeckZone?.Count ?? -1;

        /// <summary>【测试观测·2026-11-06·B3】最近一次应用快照时识别出的 **cat-2 折叠进场**（`AttachHide`）张数。
        /// 配合"节点是否回跳到起点"一起看：命中但节点没动 ⇒ 起点被 `CollapseToHostBadge` 吃掉了。生产代码不读它。</summary>
        internal int LastAttachHidesForTest => _lastAttachHides;

        /// <summary>【测试观测·2026-11-06·B3】最近一次写账本时"无节点也无锚点"的条数。
        /// 非 0 表示这些卡的换区动画被**静默放弃**（不播、不报错），是对手侧最难查的一类缺失。生产代码不读它。</summary>
        internal int LastAnchorMissesForTest => _lastAnchorMisses;

        /// <summary>【测试观测·2026-11-06·A6】最近一次应用快照时交给飞行层的**回牌库**张数。
        /// 0 而服务端牌库确实多了 ⇒ `DeckReturn` 那条通道（`AdoptFlyOutCards`）没走到。生产代码不读它。</summary>
        internal int LastDeckReturnsForTest => _lastDeckReturns;

        /// <summary>【测试观测·2026-11-06·B3】最近一次应用快照时识别出的 **cat-2 宿主展开**（`AttachReveal`）张数。
        /// 0 而服务端确实解除了结附 ⇒ 规划器没认这条迁移，或上一帧没有可信起点。生产代码不读它。</summary>
        internal int LastHostRevealsForTest => _lastHostReveals;

        /// <summary>【测试观测·2026-11-06·D1】最近一次应用快照时规划器认出的迁移**总条数**（早退之前统计）。
        /// 判"桶变了却一条都没有"（漏产）用它；分方向看另有 `Last*ForTest`。生产代码不读它。</summary>
        internal int LastTransitionsForTest => _lastTransitions;

        /// <summary>【测试观测·2026-11-06·D1】其中 `ZoneChange` 的条数 —— 夺控换半边、跨座位移交都属这类。</summary>
        internal int LastZoneChangesForTest => _lastZoneChanges;

        /// <summary>【测试观测·2026-11-06·D2】本份快照**实际启动位移**的总张数（补起点 + 飞行层接管 + 地区卡）。
        /// 端到端矩阵用它回答"这一格到底有没有在 UI 上表现"：迁移产出 ≠ 动画启动
        /// （`CanAnimate` 的门禁、距离阈值、锚点为零都会在中间把它吃掉）。生产代码不读它。</summary>
        internal int LastAnimatedForTest
            => _lastMovedCards + _lastDeckReturns + _lastStackIns + _lastStackOuts;

        /// <summary>【测试观测·2026-11-06·D2】本份快照飞进堆叠的张数（旧节点交给飞行层）。</summary>
        internal int LastStackInsForTest => _lastStackIns;

        /// <summary>【测试观测·2026-11-06·S1b】最近一次离场接管中**真正翻面**的张数
        /// （`fromFace != toFace` 且飞行层确实接管了）。0 且入堆叠 &gt; 0 ⇒ 落地朝向判据错了，
        /// 典型症状是对手打出的卡不翻面（卡背直接消失）。生产代码不读它。</summary>
        internal int LastAdoptFlipsForTest => _lastAdoptFlips;

        /// <summary>【测试观测·2026-11-06·D2】本份快照从堆叠结算出来的张数（新节点从堆叠面板起飞）。</summary>
        internal int LastStackOutsForTest => _lastStackOuts;

        /// <summary>【测试观测·2026-11-06·B3】上一份快照写进账本的姿态（`StableId` 维度，跨 `ClearAllUI` 存活）。
        /// cat-2 的取证要靠它区分"账本里有没有这张卡的上一帧"与"起点坐标对不对"。生产代码不读它。</summary>
        internal bool TryLedgerPoseForTest(int stableId, out Vector2 pos, out float scale, out bool hasPose)
        {
            if (_ledger.TryGet(stableId, out var e))
            {
                pos = e.Pose.Pos;
                scale = e.Pose.Scale;
                hasPose = e.HasPose;
                return true;
            }
            pos = Vector2.Zero;
            scale = 1f;
            hasPose = false;
            return false;
        }

        /// <summary>【测试观测·2026-10-30】当前视角那条会话的客户端卡表（只读）。生产代码不读它。</summary>
        internal CardManager ClientCardsForTest => _matchClient?.ClientCardManager;

        // ==================== GUI 注入测试观测口（2026-11-03 纯新增只读，不改任何行为） ====================

        /// <summary>【测试观测口·GUI 注入】手牌多选态（调度/弃牌）是否激活。生产代码不读它。</summary>
        internal bool HandPickActiveForTest => _handPickActive;

        /// <summary>【测试观测口·GUI 注入】场上点选目标状态机是否激活。生产代码不读它。</summary>
        internal bool ActivationTargetActiveForTest => _activationTargetActive;

        /// <summary>【测试观测口·GUI 注入】激活拖拽是否进行中。生产代码不读它。</summary>
        internal bool ActivateDragActiveForTest => _activateDragSource != null;

        /// <summary>【测试观测口·GUI 注入】场上合法点选目标（卡）数量。生产代码不读它。</summary>
        internal int ActivationLegalCardCountForTest => _activationLegalCardUids.Count;

        /// <summary>【测试观测口·GUI 注入】激活拖拽合法落点（卡）数量。生产代码不读它。</summary>
        internal int ActivateLegalTargetCountForTest => _activateLegalUids.Count;

        /// <summary>【测试观测口·GUI 注入】指定地区「**己方**争夺区半区」的屏幕中心。
        /// 拖拽出牌的合法落点就落在这个半区（`FindOwnAreaUidAt` 只认 `AreaHalf(slot, _viewSeat)`，
        /// 不是整个地区槽矩形——槽中心可能落在地区本体或对方半区）。生产代码不读它。</summary>
        internal Vector2 OwnAreaHalfCenterForTest(string areaUid)
        {
            var slot = AreaSlotForTest(areaUid);
            var half = AreaHalf(slot, _viewSeat);
            return half != null && GodotObject.IsInstanceValid(half)
                ? half.GetGlobalRect().GetCenter()
                : Vector2.Zero;
        }

        // 【测试观测·GUI 注入】最近一次上行意图（见 `SendIntentWithSeat` 内的赋值处）。生产代码不读。
        private PlayerIntent.Kind _lastIntentKindForTest;
        private string _lastIntentArg0ForTest;
        private string _lastIntentArg1ForTest;
        private int _intentSentCountForTest;

        /// <summary>【测试观测口·GUI 注入】最近一次上行意图的类别 / 首参 / 次参 / 总次数。生产代码不读它。</summary>
        internal PlayerIntent.Kind LastIntentKindForTest => _lastIntentKindForTest;
        internal string LastIntentArg0ForTest => _lastIntentArg0ForTest;
        internal string LastIntentArg1ForTest => _lastIntentArg1ForTest;
        internal int IntentSentCountForTest => _intentSentCountForTest;

        // 【测试观测·GUI 注入】PlayCard 专用记录（自动让过 Pass 会覆盖"最近一次意图"，拖拽用例不能用它判）。
        private int _playCardSentCountForTest;
        private string _lastPlayCardUidForTest;
        private string _lastPlayCardAreaUidForTest;
        private string _lastPlayCardTargetUidForTest;

        /// <summary>【测试观测口·GUI 注入】上行过多少次 PlayCard / 最近一次的卡 UID、目标地区 UID 与目标卡 UID。生产代码不读。</summary>
        internal int PlayCardSentCountForTest => _playCardSentCountForTest;
        internal string LastPlayCardUidForTest => _lastPlayCardUidForTest;
        internal string LastPlayCardAreaUidForTest => _lastPlayCardAreaUidForTest;
        /// <summary>【测试观测口】最近一次 PlayCard 上行的**目标卡** UID（空串＝没有把落点当预选目标）。
        /// 多槽/模式卡按设计发"空目标"意图、由服务端收集，这条字段是区分"空目标"与"落点锁定"的唯一凭据。</summary>
        internal string LastPlayCardTargetUidForTest => _lastPlayCardTargetUidForTest ?? "";

        /// <summary>【测试观测·GUI 注入】记录一次 PlayCard 上行（纯记录，不改行为）。
        /// 拖拽路径直接用 `_matchClient.SendIntentAs` 发意图（不走 `SendIntentWithSeat`），
        /// 故在上行点显式记一笔，供拖拽用例断言"输入链路确实触达了上行"。</summary>
        internal void NotePlayCardIntentForTest(string cardUid, string areaUid, string targetCardUid)
        {
            _playCardSentCountForTest++;
            _lastPlayCardUidForTest = cardUid;
            _lastPlayCardAreaUidForTest = areaUid;
            // 空目标按空串记（不写 null）⇒ 断言侧只比字符串，不用区分 null/""。
            _lastPlayCardTargetUidForTest = targetCardUid ?? "";
        }

        /// <summary>【测试观测口·GUI 注入】`OnAttachmentDoubleClicked` 被调用次数（双击激活链路是否被触达）。</summary>
        internal int AttachDoubleClickCountForTest => _attachDoubleClickCountForTest;
        private int _attachDoubleClickCountForTest;

        /// <summary>【测试观测口】是否已进入"场上点选激活目标"态（＝选中需目标的能力后进 CAT1 取目标）。</summary>
        internal bool ActivationTargetSelectionActiveForTest => _activationTargetActive;

        /// <summary>【测试观测口】当前"场上点选激活目标"态的合法目标数。</summary>
        internal int ActivationLegalTargetCountForTest => _activationLegalCardUids.Count;

        /// <summary>【测试入口·GUI 注入】转调**角标展开面板**的双击出口（`OnBadgeMemberActivated`）。
        ///
        /// 与 `SimulatePileMemberActivatedForTest` 同一条纪律：只绕过"悬停命中胶囊 → 开面板"这一跳
        /// （headless 下 `GetGlobalMousePosition()` 恒 (0,0)），其余全真实——面板成员集合、封印区判定、
        /// `SealedPlayUids`、可发动能力收集、取目标态与上行 `ActivateAbility` 意图都在原链路上。
        /// 生产代码不调它。</summary>
        internal void SimulateBadgeMemberActivatedForTest(string uid)
        {
            var ui = CardUIForTest(uid) ?? FindUiByKey(uid) as CardUI;
            if (ui != null && GodotObject.IsInstanceValid(ui)) OnBadgeMemberActivated(ui);
        }

        /// <summary>【测试入口·GUI 注入】场上点选激活目标后提交（`OnActivationTargetPicked`）。
        /// 只替代"几何命中"那一跳；目标合法性、清高亮、上行意图全走原链路。生产代码不调它。</summary>
        internal void SimulateActivationTargetPickedForTest(string targetUid)
        {
            if (string.IsNullOrEmpty(targetUid)) return;
            OnActivationTargetPicked(targetUid);
        }

        /// <summary>【测试入口·GUI 注入】转调资产/墓地浮层列表的**双击出口**（`OnPileMemberActivated`）。
        ///
        /// 为什么需要这条半注入通道：headless 下 `DisplayServer` 是 dummy，
        /// `GetGlobalMousePosition()` **恒为 (0,0)**（已实测 `PushInput` 四种坐标组合 + `WarpMouse` +
        /// `ParseInputEvent` 全部无效）⇒ `TickPilePeek` 的悬停判定永不成立、浮层面板开不出来。
        /// 本方法只绕过"悬停开面板"这一跳，**其余全部真实**：横置取费判定
        /// （`TryTapForTemporaryManaByDoubleClick`）、行动权门禁、上行 `TapForMana` 意图、
        /// 服务端权威入池。生产代码不调它。</summary>
        internal void SimulatePileMemberActivatedForTest(string uid)
        {
            // 【JZ-F03·2026-11-24】必须有墓地/秘社/地区卡的回退查找：墓地卡登记在 `_graveyardCardUIMap`，
            // 不在 `_cardUIMap` ⇒ 旧写法在这里恒返回 null，"墓地行动双击"根本进不去（用例会假绿/假红）。
            var ui = CardUIForTest(uid) ?? FindUiByKey(uid) as CardUI;
            if (ui != null && GodotObject.IsInstanceValid(ui)) OnPileMemberActivated(ui);
        }

        /// <summary>服务端拒绝意图（IntentResult.Success=false）：弹出可见提示（联机提示窗，点窗外不关闭）。
        /// 例如激活目标非法、缺优先权、费用不足等——避免玩家"点了没反应"。</summary>
        private void OnClientIntentRejected(Script.Net.IntentResult result)
        {
            if (result == null) return;
            // 【2026-11-15】被动悬浮检视（`InspectByHover`）被拒 ⇒ **只记日志，不弹模态窗**。
            // 理由：它由"鼠标划过"自动发出，玩家没有发起任何操作；服务端拒绝的典型原因是授权在
            // 上一帧刚失效（监控员被横置 / 移出地区 / 清空文本），属规则上正确的拒绝。
            // 用模态窗提示"操作被服务端拒绝"会打断对局，且玩家无从理解（他只是在看卡）。
            // 必须按 intentId 精确比对：别的意图被拒仍要弹窗。
            if (GodotObject.IsInstanceValid(_badgePeek)) _badgePeek.ReconcileAssetTaps(result.IntentId);
            if (!string.IsNullOrEmpty(_inspectUplinkIntentId) && _inspectUplinkIntentId == result.IntentId)
            {
                _inspectUplinkIntentId = null;
                GD.Print($"[ArenaOl] 悬浮检视被服务端拒绝（{result.Error}）→ 静默忽略（被动预览，不弹窗）");
                return;
            }
            // 【2026-11-07·用户口径】"服务端有回执的情况下再确保退出一次"。
            // 蒙版退出**从不以回执为前提**（上行瞬间就已退出，见 `OnLocalHandCardDragEnded`），
            // 这里只是兜底：真收到本条蒙版上行的回执 ⇒ 再退一次（`ExitOnlineMask` 幂等，已关时无操作）。
            // 必须按 intentId 精确比对：否则玩家关掉重开后，一条迟到的旧回执会把新蒙版误关。
            if (!string.IsNullOrEmpty(_maskUplinkIntentId) && _maskUplinkIntentId == result.IntentId)
            {
                int seat = _maskUplinkSeat;
                _maskUplinkIntentId = null;
                ExitOnlineMaskForSeat(seat, "服务端回执兜底");
            }
            // 【P3】先撤本地表现（手牌卡恢复、预测卡飞回），再弹提示。
            // 只回退表现：Model 从未被预测改过，所以这里没有任何"状态回滚"。
            CancelLocalPresentation(result.IntentId);
            // 【PmPad】服务端拒绝原因同时回填面板回执：文本框那条链路只有弹窗，面板要"原地看到为什么失败"
            _pmPad?.ShowReceipt(false, string.IsNullOrEmpty(result.Error) ? "操作被服务端拒绝。" : result.Error);
            ShowNoticeWindow(string.IsNullOrEmpty(result.Error)
                ? "操作被服务端拒绝。"
                : $"操作被服务端拒绝：{result.Error}");
        }

        /// <summary>
        /// 【2026-11-22】统一"单一提示窗"出口（同屏只保留一个）：服务端回执拒绝与**本地前置门禁**共用。
        /// 前置门禁（没行动权等）在本地就要弹，不能等上行回来，否则玩家会先被要求选分支/选目标。
        /// </summary>
        private void ShowNoticeWindow(string text)
        {
            CancelPassPrompt();
            _matchSettings?.YieldToMatch();
            if (string.IsNullOrEmpty(text)) text = "操作被拒绝。";
            if (_noticeWindow != null && GodotObject.IsInstanceValid(_noticeWindow) && !_noticeWindow.IsQueuedForDeletion())
                return;   // 同屏只保留一个提示（已关闭、等帧末回收的那一个不算）
            _noticeWindowOpen = true;
            var notice = new OnlineNoticeWindow();
            _noticeWindow = notice;
            AddChild(notice);
            // 关闭即清引用：`QueueFree` 要到帧末才生效，字段若留着"排队中"的旧节点，
            // 同帧内的下一句提示会被上面的"只保留一个"误挡（用户侧表现＝被拦却没有提示）。
            notice.OnClosed = () =>
            {
                _noticeWindowOpen = false;
                if (ReferenceEquals(_noticeWindow, notice)) _noticeWindow = null;
            };
            notice.Init(text);
            WindowCenter.PopupCentered(notice);
        }

        /// <summary>
        /// 【2026-11-22·用户报障】**本地出牌前置门禁**：拖出牌的"第一步"就判有没有行动权／是不是
        /// 自己的行动步骤／基础行动窗口是否关闭，命中即提示并**不再进入任何选择流程**（选分支/选目标/付费）。
        ///
        /// 判据＝`ClientTurnManager.CheckPlayCardGate(fullAuthority:false)`（与服务端同一份实现，
        /// 只判客户端投影下绝不会误判的三类）。忠诚与持续效果封锁**刻意不在客户端判**：客户端拿不到
        /// 忠诚替代许可（`EffectEngine` 未注入），本地判会误拦"有替代"的卡；那两类由服务端在
        /// `GodotIntentRouter` 的入口检查拦住（同样在任何选择请求下发之前）。
        /// </summary>
        private bool PassLocalPlayGate(CardInstance inst, out string reason)
        {
            reason = null;
            var tm = _matchClient?.ClientTurnManager;
            if (tm == null || inst == null) return true;
            return tm.CheckPlayCardGate(_actingSeat, inst.UID, out reason, out _, fullAuthority: false);
        }


        /// <summary>把决策请求中的 UID 解析成可读文字（卡名/地区名/触发名）。</summary>
        private string ResolveChoiceLabel(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return "（未命名）";
            // 玩家卡（手牌/争夺区/附属等）
            var inst = _matchClient?.ClientZoneManager != null ? FindInstanceInAllZones(uid) : null;
            if (inst != null)
            {
                if (inst.PlayerTemplate != null) return inst.PlayerTemplate.CardName ?? uid;
                if (inst.AreaTemplate != null) return inst.AreaTemplate.CardName ?? uid;
                if (inst.CouncilTemplate != null) return inst.CouncilTemplate.CardName ?? uid;
            }
            // 地区实例（独立 CardManager 中的地区卡）
            var area = _matchClient?.ClientAreaManager?.GetOrderedAreaInstances()?.Find(a => a != null && a.UID == uid);
            if (area?.AreaTemplate != null) return area.AreaTemplate.CardName ?? uid;
            return uid;
        }

        /// <summary>在客户端投影 ZoneManager 的全部区域桶里按 UID 查卡实例。</summary>
        private Script.Game.Entities.CardInstance FindInstanceInAllZones(string uid)
        {
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return null;
            foreach (var z in new[] { CardZone.Hand, CardZone.Graveyard, CardZone.AssetZone, CardZone.AreaZone, CardZone.AttachedZone, CardZone.SealedZone, CardZone.CouncilZone, CardZone.ScoreZone, CardZone.Stack })
            {
                foreach (var inst in zone.GetZoneCards(z, 0))
                    if (inst != null && inst.UID == uid) return inst;
                for (int p = 1; p <= 2; p++)
                    foreach (var inst in zone.GetZoneCards(z, p))
                        if (inst != null && inst.UID == uid) return inst;
            }
            return null;
        }

        // ==================== 快照渲染（全量重建） ====================
        /// <param name="moveFrom">【2026-10-21】/【2026-11-03·M0】快照前的「UID → 屏幕位置 + 朝向」
        /// （结构变化或视觉状态变化时才非空）。重建出的新节点既没有旧位置也没有旧朝向，
        /// 必须靠这张表把它们拉回起点、并把翻面的"旧面"接上。</param>
        private void ApplySnapshot(GameSnapshot snap, Dictionary<string, CardPose> moveFrom = null)
        {
            if (_matchClient == null) return;
            RebuildCardLayer(snap, moveFrom);
            HideActiveStackLandingTargets();
            ApplySnapshotChrome(snap);
            // 【P4】快照是权威：预测卡按新快照静默吸附（成功即销毁，未处理则继续占位）
            SyncLocalPresentations();
            if (UI_PROBE) ProbeMisplacedCards();
        }

        // ==================== 【诊断·坐标偏移】 ====================
        // 用 `UWPRO_UI_PROBE=1` 开启（默认关闭 ⇒ 每份快照只是一次静态 bool 判断，零开销）。
        // 保留理由：用户报的「切视角后卡全不显示」还没复现过，下一轮真机取证就靠它。
        // 排查完可以整段删掉（`ProbeMisplacedCards` + `FlipProbeEnabled` + `--wp-flip` 那段）。
        private static readonly bool UI_PROBE = OS.GetEnvironment("UWPRO_UI_PROBE") == "1";
        private static readonly bool FlipProbeEnabled =
            System.Array.IndexOf(OS.GetCmdlineArgs(), "--wp-flip") >= 0
            || System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--wp-flip") >= 0;   // `--` 之后的只能从 UserArgs 取
        private float _flipProbeTimer;

        private void ProbeMisplacedCards()
        {
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return;

            for (int seat = 1; seat <= 2; seat++)
            {
                CheckZone(CardZone.Hand, HandCtr(seat), seat);
                CheckZone(CardZone.AssetZone, AssetCtr(seat), seat);
                CheckZone(zone.HasHeadquarters(seat) ? CardZone.HeadquartersZone : CardZone.Graveyard, GraveZoneOf(seat), seat);
            }

            // 【B 现象】"所有卡都不显示"：映射里有节点但一个可见的都没有。
            // 用户报：「部分情况下 F1/F2 切视角所有卡全部不显示，再按两下空格界面又恢复正常」。
            int mapped = 0, visible = 0;
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                mapped++;
                if (ui.Visible) visible++;
            }
            if (mapped > 0 && visible == 0)
                GD.Print($"[PROBE] 🔴🔴 所有卡都不可见：映射 {mapped} 张、可见 0 张（视角 P{_viewSeat}）");

            var counts = new System.Collections.Generic.Dictionary<string, int>();
            CountCards(this);
            foreach (var kv in counts)
                if (kv.Value > 1) GD.Print($"[PROBE] 🔴 uid {kv.Key} 在 UI 上有 {kv.Value} 个节点（残留）");
            return;

            void CheckZone(CardZone z, Control ctr, int seat)
            {
                if (ctr == null) return;
                var list = zone.GetZoneCards(z, seat);
                if (list == null) return;
                foreach (var inst in list)
                {
                    if (inst == null || string.IsNullOrEmpty(inst.UID)) continue;
                    var ui = CardUIForTest(inst.UID);
                    if (ui == null || !GodotObject.IsInstanceValid(ui))
                    {
                        GD.Print($"[PROBE] 🔴 {z}/P{seat} 卡 {inst.UID} 没有 UI 节点");
                        continue;
                    }
                    var parent = ui.GetParent();
                    bool ok = z.IsGraveyardLike() ? IsUnder(ui, ctr) : ReferenceEquals(parent, ctr);
                    if (!ok)
                        GD.Print($"[PROBE] 🔴 {z}/P{seat} 卡 {inst.UID} 挂错容器："
                                 + $"实际父={parent?.Name}（{parent?.GetType().Name}） 期望={ctr.Name} "
                                 + "｜Pos=" + PosText(ui.Position) + " Global=" + PosText(ui.GlobalPosition)
                                 + " Target=" + PosText(ui.TargetPosition)
                                 + "｜容器Global=" + PosText(ctr.GlobalPosition) + " 容器Size=" + PosText(ctr.Size));
                    else
                    {
                        var rect = ctr.GetGlobalRect();
                        if (!rect.Grow(12f).HasPoint(ui.GlobalPosition))
                            GD.Print($"[PROBE] ⚠️ {z}/P{seat} 卡 {inst.UID} 坐标出界："
                                     + "Global=" + PosText(ui.GlobalPosition) + " Pos=" + PosText(ui.Position)
                                     + " Target=" + PosText(ui.TargetPosition)
                                     + " 容器矩形=" + PosText(rect.Position) + "+" + PosText(rect.Size));
                    }
                }
            }

            static bool IsUnder(Node node, Node ancestor)
            {
                for (var p = node?.GetParent(); p != null; p = p.GetParent())
                    if (ReferenceEquals(p, ancestor)) return true;
                return false;
            }

            void CountCards(Node node)
            {
                if (node == null) return;
                foreach (Node child in node.GetChildren())
                {
                    if (child is CardUI cu && cu.Instance != null && !string.IsNullOrEmpty(cu.Instance.UID))
                    {
                        counts.TryGetValue(cu.Instance.UID, out int n);
                        counts[cu.Instance.UID] = n + 1;
                    }
                    CountCards(child);
                }
            }
        }

        /// <summary>
        /// 【LC001 西比尔·2026-11-08】把"可检视的牌库顶那张"接到对应牌库面板的悬浮预览。
        ///
        /// 数据全部来自模型层：`SnapshotFilter` 只对**授权者本人**填 `DeckTopReveal`（其余人恒 null），
        /// 所以这里不需要再判规则、也不可能泄露对手牌库。无权检视 ⇒ 清空委托（悬浮不弹任何东西）。
        /// 实例走 `RebuildFromRef`（快照引用 → 实例的唯一通道）：牌库在客户端是 `hidden_` 占位，没有模板。
        /// </summary>
        private void UpdateDeckTopPeek(GameSnapshot snap)
        {
            for (int seat = 1; seat <= 2; seat++)
            {
                var zone = DeckZoneOf(seat);
                if (zone == null) continue;
                var r = snap?.DeckTopReveal;
                if (r == null || r.ZoneOwnerId != seat)
                {
                    zone.TopPeekProvider = null;
                    continue;
                }
                var inst = _matchClient?.ClientCardManager?.RebuildFromRef(r);
                zone.TopPeekProvider = inst == null ? null : (System.Func<CardInstance>)(() => inst);
            }
        }

        /// <summary>
        /// 【2026-11-06·A1】卡片层重建：`ClearAllUI` → 逐区重建 → 排版 → 起点回跳。
        ///
        /// 与 <see cref="ApplySnapshotChrome"/> 拆开的唯一目的：让"内容零变化"的快照**不销毁卡片节点**。
        /// 原实现每份快照都整桌重建，而服务端每个意图推一份、结算收尾再推一份 ⇒ 一次约 1 秒的换区飞行
        /// 几乎必然被下一份快照销毁重启，肉眼就是"原地刷新"（用户实测"抽牌不飞"的直接原因之一）。
        ///
        /// 段内顺序**不得调整**：`ArrangeAll` 写完静止位 → `SyncSmoothTargets` 自锁目标 → 起点回跳。
        /// </summary>
        private void RebuildCardLayer(GameSnapshot snap, Dictionary<string, CardPose> moveFrom)
        {
            if (_matchClient == null) return;
            // 【2026-11-07·R1】四段耗时打点：关闭时只是几个 bool 判断，零开销。
            ulong t0 = 0, tClear = 0, tArrange = 0, tLedger = 0;
            if (TimingLogEnabled) t0 = Time.GetTicksUsec();
            // 【R1b】子步骤打点：把"建节点 + 排版"那一段拆开（见 `TimingVerboseEnabled`）。
#if GODOT_WEB
            ulong peakStart = WebPerfParams.SnapshotPerf ? Time.GetTicksUsec() : 0;
            ulong longest = 0;
            int step = 0, slowStep = -1;
#endif
            var vSteps = TimingVerboseEnabled ? new System.Text.StringBuilder() : null;
            ulong vLast = 0;
            if (TimingLogEnabled) vLast = Time.GetTicksUsec();
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            // First-layer marks in order: clear, players, decks, areas, field, remaining, layout, targets.
            bool auditParts = WebPerfParams.FrameAudit;
            bool firstAudit = !_partHistoryReady;
            ulong partStart = auditParts ? Time.GetTicksUsec() : 0;
            int partId = 0;
#endif
            void Mark(string name)
            {
#if GODOT_WEB
                if (peakStart != 0)
                {
                    ulong stamp = Time.GetTicksUsec();
                    ulong duration = stamp - peakStart;
                    if (duration > longest) { longest = duration; slowStep = step; }
                    peakStart = stamp;
                    step++;
                }
#endif
#if GODOT_WEB && !UWPRO_WEB_RELEASE
                if (auditParts)
                {
                    ulong elapsed = Time.GetTicksUsec() - partStart;
                    WebDiagnostics.Mark(firstAudit ? "audit.initialPart" : "radio.part", $"{partId++} {elapsed}");
                    partStart = Time.GetTicksUsec();
                }
#endif
                if (vSteps == null) return;
                ulong now = Time.GetTicksUsec();
                if (vSteps.Length > 0) vSteps.Append(" + ");
                vSteps.Append(name).Append(' ').Append(((now - vLast) / 1000.0).ToString("F2"));
                vLast = now;
            }
            // 【2026-11-04·M3】cat-2 折叠靠它判"上一帧这张卡是否可见"（决定要不要播缩+淡出），
            // 所以必须在重建开始前置好、重建结束清掉 —— 生命周期严格限定在一次重建内。
            _animPoses = moveFrom;
            _lastMovedCards = 0;   // 本份快照的位移计数：重建中途无起点表时保持 0，不带上一份的残留
            // 【2026-11-08·7-1】分区脏重建入口：`ForceFullRebuild` 或首次/换视角后走整桌清空，
            // 其余情况逐区比签名，只重放变了的区。`forceAll` 一旦为真，行为与改造前逐行等价。
            // 【7-1】重建前先清空"本次已建"集合：判重口径必须是**本次重建范围内**，
            // 不能再用 `_cardUIMap.ContainsKey` —— 分区化之后映射里可能还留着**别的区**的旧节点
            // （如"争夺区 → 手牌"时，争夺区那个节点要等本方法之后才被清），
            // 用它判重会让这张卡在手牌区被整段跳过、继续挂在争夺区旧节点上。
            _rebuiltUids.Clear();
            bool forceAll = ForceFullRebuild || !_partHistoryReady;
            _partTrace.Clear();
            _partSkipped = 0;
            if (forceAll)
            {
                ClearAllUI();
                _partSig.Clear();
                _partHistoryReady = true;
            }
            if (TimingLogEnabled) tClear = Time.GetTicksUsec();
            Mark(forceAll ? "清空(全量)" : "清空(分区)");

            var zone = _matchClient.ClientZoneManager;
            if (zone != null)
            {
                // 手牌/墓地/资产区：ZoneManager 投影区域桶（玩家卡，PlayerTemplate != null）
                // 【P1】座位→容器走视角归一：本方恒在下方
#if GODOT_WEB
                ulong playerStart = peakStart;
                void PlayerMark(int part)
                {
                    if (playerStart == 0) return;
                    ulong now = Time.GetTicksUsec();
                    ulong elapsed = now - playerStart;
                    if (elapsed >= 4000) WebDiagnostics.Mark("ui.player", $"{part} {elapsed}");
                    playerStart = now;
                }
#endif
                RebuildHandPart(RebuildPart.Hand1, 1, zone.GetZoneCards(CardZone.Hand, 1), forceAll);
#if GODOT_WEB
                PlayerMark(0);
#endif
                RebuildHandPart(RebuildPart.Hand2, 2, zone.GetZoneCards(CardZone.Hand, 2), forceAll);
#if GODOT_WEB
                PlayerMark(1);
#endif
                GraveZoneOf(1)?.SetHeadquarters(zone.HasHeadquarters(1));
                GraveZoneOf(2)?.SetHeadquarters(zone.HasHeadquarters(2));
                RebuildGraveyardPart(zone.GetGraveyardCards(1), zone.GetGraveyardCards(2), forceAll);
#if GODOT_WEB
                PlayerMark(2);
#endif
                RebuildAssetPart(RebuildPart.Asset1, 1, zone.GetZoneCards(CardZone.AssetZone, 1), forceAll);
#if GODOT_WEB
                PlayerMark(3);
#endif
                RebuildAssetPart(RebuildPart.Asset2, 2, zone.GetZoneCards(CardZone.AssetZone, 2), forceAll);
#if GODOT_WEB
                PlayerMark(4);
#endif
            }
            Mark("玩家区");

            // 牌库：数据在独立投影 DeckManager（ZoneManager.GetZoneCards(Deck) 恒空），从 ClientDeckManager 取
            RebuildDecks();
            Mark("牌库");

            // 场上地区：数据在独立投影 AreaManager（不在 ZoneManager 的 AreaZone 桶），从 ClientAreaManager 取。
            // 【7-1·第二批】地区实例列表**取一次用两处**（签名 + 重放）：同一次重建里让签名与渲染读同一份列表，
            // 否则"签名看到 A、渲染看到 B"就成了签名不完备的经典来源。
            var areaInstances = _matchClient?.ClientAreaManager?.GetOrderedAreaInstances();
            if (BeginPart(RebuildPart.Areas, SigAreas(areaInstances), forceAll)) RebuildAreas(areaInstances);
            else
            {
                // 槽位身份没变时只更新数字和描边，不推进地区代数。
                foreach (var slot in _areaSlots)
                {
                    slot.SetStatsDependencies(zone, _matchClient.ClientPlayerManager);
                    slot.RefreshStatsLabels();
                }
                ApplyMaskAreaHighlights(MaskAreaTint(MaskOf(_viewSeat)));
            }
            Mark("地区");

            // 争夺区角色/暗藏卡：ZoneManager 的 AreaZone 桶，按地区 + 控制者归属到对应 AreaSlot 的争夺区
            if (zone != null)
            {
                var areaZoneCards = zone.GetZoneCards(CardZone.AreaZone, 0);
                var fieldSignature = SigAreaZone(areaZoneCards);
                if (BeginPart(RebuildPart.AreaZone, fieldSignature, forceAll))
                    RebuildAreaZoneCards(areaZoneCards, fieldSignature);
            }
            Mark("争夺区");

            // P2：秘社区 / 附属封印区 / 分数区 / 堆叠 / 势力标记（与单机 Arena 对齐）
            // 【7-1·第二批】顺序不得调整：Council 先于 AttachSeal（后者按 `_councilCardUIMap` 找秘社宿主），
            // 地区先于分数区，赢取的卡由分数区登记新节点。
            if (BeginPart(RebuildPart.Council, SigCouncil(snap), forceAll)) RebuildCouncils(snap);
            var attachments = SigAttachSeal();
            if (BeginPart(RebuildPart.AttachSeal, attachments, forceAll)) RebuildAttachmentsAndSeals(attachments);
            var scoreSignature = SigScore();
            if (BeginPart(RebuildPart.Score, scoreSignature, forceAll)) RebuildScoreZone(scoreSignature);
            // 堆叠 / 势力标记**不分区**：它们不是卡节点重建 —— 堆叠条目自带 S7 的差异淡入（自己就有"变没变"的判据，
            // 再套一层签名等于两套口径），势力标记是幂等的几行文字（5 个槽位，成本可忽略）。
            Mark("Attachments");
            RefreshStackUI();
            Mark("Stack");
            RefreshAreaMarks();

            if (BeginPart(RebuildPart.WorldDeck, SigWorldDeck(), forceAll)) RebuildWorldDeck();
            Mark("其余");

            ArrangeAll();
            Mark("ArrangeAll");

            // 【2026-10 修复·横置卡偏移】ArrangeAll() 内的 ArrangeAreas() 会**再次写入槽位 Position/Size**，
            // 而卡片是槽位的子孙 ⇒ 全局坐标随之改变，排版瞬间写入的目标值即成为陈旧值
            // （联机独有：单机 ArrangeAreas 只在建/删区调用，排版路径不碰槽位）。
            // 因此在全部排版结束后统一自锁一次平滑目标，槽位后移、卡片旋转都不会被 _Process 拉偏。
            SyncSmoothTargets();
            if (TimingLogEnabled) tArrange = Time.GetTicksUsec();
            Mark("自锁");
            if (vSteps != null) GD.Print($"[R1b] 子步骤 {vSteps}（ms）");

            // 【2026-10-21】换区平滑移动：**必须在 `SyncSmoothTargets()` 之后**（它会把所有卡的
            // `TargetPosition` 覆盖成当前位置，先回跳会被抹成零位移）。这里把新节点拉回旧屏幕位置、
            // 抬一层，随后 `CardUI._Process` 的插值就会把它们飞向新位；下一份快照读到的是"飞行中的当前位置"，
            // 天然抗打断，不需要任何动画队列。
            //
            // 【2026-11-06·A3】回跳之前先把**本份排版后的姿态**写进账本（此时 `GlobalPosition` 还是静止位，
            // 一旦 `ApplyAll` 回跳就不再是了）。下一份快照规划迁移时读的就是它 ——
            // 牌库/堆叠这种"没有卡节点"的桶也在这里拿到锚点姿态，于是"抽牌从牌堆起飞"不再需要猜。
            WriteLedger(snap);
            _syncedOrigins.Clear();
            Mark("Ledger");
            if (TimingLogEnabled) tLedger = Time.GetTicksUsec();

            if (moveFrom != null && moveFrom.Count > 0)
            {
                // 【2026-11-03·M0】同一份起点表同时驱动两件事：位移回跳 + 翻面接线（`CardFlipAnim`）。
                // 原地翻面也走这里 —— `ShouldFlip` 不看位移距离，所以"没动、只是翻过来"同样出动画。
                var r1 = CardMoveAnim.ApplyAll(_cardUIMap, moveFrom);
                // 【2026-11-04·M1】墓地是独立表（见 `_graveyardCardUIMap` 的注释），必须单独跑一遍：
                // 少这一行，"进墓地"就会从墓地面板左上角冒出来再滑几像素，而不是从战场飞入。
                var r3 = CardMoveAnim.ApplyAll(_graveyardCardUIMap, moveFrom);
                var r2 = CardMoveAnim.ApplyAll(_councilCardUIMap, moveFrom);
                // 【2026-11-04·M4】地区卡没有 `TargetPosition`，走"自持平滑目标"（`AreaCardUI.SmoothTarget`）。
                // 同样必须排在这一步（`ArrangeAll` + `SyncSmoothTargets` 之后），否则终点是排版前的陈旧位。
                int areaMoved = CardMoveAnim.ApplyArea(_areaCardUIMap, moveFrom);
                int moved = r1.Moved + r2.Moved + r3.Moved;
                int flipped = r1.Flipped + r2.Flipped + r3.Flipped;
                // 【2026-11-04·M5】尺寸过渡的计数：抽牌/洗回这类"缩略牌 ↔ 真卡"才该非零。
                // 它恒为 0 而实际发生了跨牌库移动 ⇒ 起点系数没接上（`CardPose.Scale`）。
                int scaled = r1.Scaled + r2.Scaled + r3.Scaled;

                // 【2026-11-06·D2】本份快照**实际启动位移**的张数 —— 端到端矩阵据此断言
                // "这一格真的在 UI 上表现了"，而不是只看"规划器产出了迁移"。
                // 两者缺一不可：迁移产出但 `CanAnimate` 挡掉，同样是瞬移，只是不报错。
                _lastMovedCards = moved + areaMoved;

                if ((moved > 0 || flipped > 0 || scaled > 0 || areaMoved > 0 || _lastDeckReturns > 0) && VerbosePresentation)
                    GD.Print($"[ArenaOl][表现] 换区平滑移动 {moved} 张、翻面 {flipped} 张、尺寸过渡 {scaled} 张"
                        + $"、地区卡 {areaMoved} 张、抽牌起飞 {_lastDrawOrigins} 张"
                        + $"、宿主展开 {_lastHostReveals} 张、回牌库 {_lastDeckReturns} 张"
                        + $"、入堆叠 {_lastStackIns} 张、出堆叠 {_lastStackOuts} 张"
                        + $"（候选 {moveFrom.Count} 张有旧姿态）");
            }

            // 【2026-11-07·R1】四段耗时（微秒 → 毫秒）：决定 R2 该拆哪一段的唯一依据。
            if (TimingLogEnabled)
            {
                ulong tEnd = Time.GetTicksUsec();
                int nodes = _cardUIMap.Count + _graveyardCardUIMap.Count
                            + _councilCardUIMap.Count + _areaCardUIMap.Count;
                // 【R2-1】牌库卡背也是节点（每张牌一个 `CardUI`），必须计入 —— 否则"省掉了 100 个节点"
                // 这件事在指标里完全看不见（这也是当初误判"排版很贵"的原因之一）。
                int deckBacks = (_p1DeckZone?.Count ?? 0) + (_p2DeckZone?.Count ?? 0);
                GD.Print($"[R1][timing] 重建 {(tEnd - t0) / 1000.0:F2}ms"
                         + $" = 清空 {(tClear - t0) / 1000.0:F2}"
                         + $" + 排版 {(tArrange - tClear) / 1000.0:F2}"
                         + $" + 账本 {(tLedger - tArrange) / 1000.0:F2}"
                         + $" + 动画/收尾 {(tEnd - tLedger) / 1000.0:F2}"
                         + $"；节点 {nodes + deckBacks} 张（手牌+墓地+秘社+地区 {nodes} · 牌库卡背 {deckBacks}）");
                // 【7-1】分区重放明细：`重放` 为空 ＝ 玩家区一个都没动（纯场上变化），
                // 这时玩家区那 76ms 被整段省掉 —— 取数时看这一项判断 7-1 的真实命中率。
                GD.Print($"[R3][timing] 分区 重放={( _partTrace.Length > 0 ? _partTrace.ToString() : "无")}"
                         + $" 跳过={_partSkipped}");
            }
            Mark("Motion");
#if GODOT_WEB
            if (longest >= 4000) WebDiagnostics.Mark("ui.slowest", $"{slowStep} {longest}");
#endif
            LastRebuiltPartsForTest = _partTrace.ToString();
            LastSkippedPartsForTest = _partSkipped;
            RebuildCountForTest++;

            // 诊断日志：战场重建完成（用于排查"进入对战后没有卡牌"这类问题——能从日志直接看到手牌/场上数量）
#if GODOT_WEB
            if (VerbosePresentation)
#endif
            GD.Print($"[ArenaOl] 战场已按快照重建：手牌 {_p1Hand?.GetChildCount() ?? 0}/{_p2Hand?.GetChildCount() ?? 0}"
                + $"，争夺区 {CountAllAreaCards()} 张，地区 {_areaSlots.Count} 个，堆叠 {_stackContainer?.GetChildCount() ?? 0}");
            LogTappedCardSample();

            _animPoses = null;   // 只服务本次重建（见方法开头的注释）
        }

        /// <summary>
        /// 【2026-11-06·A1】非卡片层刷新：文案 / 分数 / 费用池 / 悬停镜像 / 展示提示 / 高亮 / 调度框。
        ///
        /// 这些都与"卡在哪儿"无关，所以"内容零变化"的快照只跑这一段 —— 卡片节点不销毁，
        /// 正在飞行的卡不会被中途打断。**不得在此触碰 `_cardUIMap` 里的节点位置**。
        /// </summary>
        private void ApplySnapshotChrome(GameSnapshot snap)
        {
            if (snap == null) return;
            SyncCounterMotion(snap);

            // 【FIX07·2026-11-14】牌库顶可检视授权（LC001）必须在**每一份被应用的快照**上刷新。
            // 原先只在 `ApplySnapshot`（重建路径）里调 ⇒ 零变化捷径（`cmds.Count == 0 && !animate`）
            // 应用的那份快照**完全不碰** `TopPeekProvider`：授权在那份快照里被撤销/转移时，
            // 取卡委托会继续指向旧卡（悬浮弹出一张已经不在顶上的牌）。
            // 放在 `ApplySnapshotChrome` 是因为它是"所有快照应用路径"的唯一公共收口。
            UpdateDeckTopPeek(snap);
            RefreshCorePlayPermissions(snap.View?.CorePlayUids);

            var turn = _matchClient?.ClientTurnManager;
            if (_phaseLabel != null && turn != null)
            {
                // 四行文案（回合/先手/步骤/行动权）唯一口径在 TurnManager.TurnStatusText（与单机 Arena 同口径）；
                // 对抗步骤的地区前缀由服务端快照 CombatAreaNo 投影驱动（客户端无权威地区游标）。
                _phaseLabel.Text = turn.TurnStatusText;
            }

            // 分数显示：只显示胜利分数（费用池已移到 PlayerXArea/AssetContainer/AssetLabel）
            // 【2026-10-20·用户口径】分数标签已在**分数区内部**，且面板本身就按座位分开放，
            // 故文案不再带"本方/对手"前缀（去掉重复信息），统一"分数：X" + 封/附同款角标风格。
            if (snap.Players != null && snap.Players.Count > 0)
            {
                var l1 = ScoreLabelOf(1);
                if (l1 != null)
                {
                    l1.Text = $"分数：{snap.Players[0].ScoreTotal}";
                }
            }
            if (snap.Players != null && snap.Players.Count > 1)
            {
                var l2 = ScoreLabelOf(2);
                if (l2 != null)
                {
                    l2.Text = $"分数：{snap.Players[1].ScoreTotal}";
                }
            }

            // 费用池（对标单机 Arena.RefreshAssetLabels）：费用：可用/总 + 颜色忠诚 + 领域忠诚
            RefreshOnlineAssetLabels(snap);
            // 【2026-10-30】横置取费后快照回来：悬停面板里的镜像卡要跟着变横置态（否则"点了没反应"）
            RefreshPeekIfOpen();

            // 游戏结束展示：由 `ShowMatchResult`（服务端房间广播的权威结果）驱动；
            // 快照里的 `IsGameOver` 是"对局已结束"的**全局**标志（双方都为 true），不能用来推断胜者。
            if (_resultLabel != null) _resultLabel.Visible = _matchResultShown;

            // 【2026-11-03·DQ011】公开展示：按 `RevealLog` 的 `Seq` 水位增量弹"某某展示了「某卡」"。
            // 必须在卡片层重建/排版之后（提示条要压在最上层）—— 故本方法恒在 `RebuildCardLayer` 之后调用。
            _historyDrawer?.ApplySnapshot(snap, _viewSeat);
            if (string.IsNullOrEmpty(snap.PublicHistoryMatchId)) FlushRevealLog(snap);
            else if (snap.PublicHistory != null)
            {
                // Only build the newest two hints across all public event categories.
                var newest = new Queue<PublicHistoryEvent>(2);
                foreach (var ev in snap.PublicHistory)
                {
                    if (ev == null || ev.Seq <= _publicToastBaseline) continue;
                    _publicToastBaseline = ev.Seq;
                    if (ev.Kind is not (PublicHistoryKind.Reveal or PublicHistoryKind.Score
                        or PublicHistoryKind.Terminated or PublicHistoryKind.TargetLost)) continue;
                    if (newest.Count == 2) newest.Dequeue();
                    newest.Enqueue(ev);
                }
                foreach (var ev in newest)
                {
                    var reveal = ev.RevealSeq == 0 ? null : snap.RevealLog?.Find(r => r?.Seq == ev.RevealSeq);
                    if (reveal != null) _revealToast?.Push(reveal, _matchClient?.ClientCardManager);
                    else _revealToast?.PushText(MatchHistoryDrawer.Describe(ev, _viewSeat, includeDetails: false));
                }
            }

            // 快照即权威状态：每次应用后刷新「可发动」高亮（联机无本地优先权变更事件）
            RefreshActivateHighlights();

            // 【2026-09 修复·用户实测"地区没有正常高亮 / 选目标高亮消失"】**重建后必须补回"本地选目标"高亮**：
            // `ClearAllUI()` 会把所有卡/地区的高亮与"已选中"态一并清掉，而快照延迟策略有 1.5s 上限
            // （`SnapshotMaxDeferSeconds`）⇒ 玩家在选择窗里稍微多想一会儿，快照就会强制应用并把高亮抹掉
            // （表现为"地区没有正常高亮"，且点选目标的手感全丢）。故按当前本地交互状态**重新施加**一次。
            ReapplyLocalSelectionHighlights();

            // 【第0回合·调度】进入第 0 回合且尚未上报 → 本地弹出调度框（客户端驱动，见 EnsureMulliganPrompt）
            EnsureMulliganPrompt();
        }

        /// <summary>
        /// 【2026-11-03·DQ011】把快照里的"公开展示"事件流按 `Seq` 水位增量呈现到 <see cref="PublicRevealToast"/>。
        ///
        /// 三条口径：
        ///  ① **首次对齐不回放**：刚进战场（水位=0）时只把水位推到当前最大值 —— 否则一进对局就糊一屏
        ///     历史台词（断线重连同理，历史条目本身仍然保留在快照里，不影响任何规则）；
        ///  ② **一次最多补 2 条**：网络抖动/切座位积压时，只弹最新两条，多余的直接推进水位（不糊屏）；
        ///  ③ 只呈现 `Seq` 大于水位的条目 ⇒ 同一份快照重复应用也不会重复弹。
        /// </summary>
        private void FlushRevealLog(GameSnapshot snap)
        {
            if (_revealToast == null || !GodotObject.IsInstanceValid(_revealToast)) return;
            var log = snap?.RevealLog;

            long maxSeq = 0;
            if (log != null)
                foreach (var ev in log)
                    if (ev != null && ev.Seq > maxSeq) maxSeq = ev.Seq;

            if (!_revealBaselineInitialized)
            {
                _revealBaselineInitialized = true;
                _lastRevealSeq = maxSeq;
                return;
            }
            if (log == null || maxSeq <= _lastRevealSeq) return;

            var fresh = new System.Collections.Generic.List<Script.Net.RevealEventSnap>();
            foreach (var ev in log)
                if (ev != null && ev.Seq > _lastRevealSeq) fresh.Add(ev);
            if (fresh.Count == 0) return;

            fresh.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            int start = fresh.Count > 2 ? fresh.Count - 2 : 0;   // 积压时只补最新的两条
            for (int i = start; i < fresh.Count; i++)
                _revealToast.Push(fresh[i], _matchClient?.ClientCardManager);
            _lastRevealSeq = maxSeq;
        }

        /// <summary>
        /// 【2026-09】快照全量重建后，按当前本地交互状态**补回**选目标高亮与"已选中"态：
        ///  · 整窗多选（JC062/JC021）→ `RefreshOnlineMultiPick()`（重算候选 + 已选中视觉 + 窗面计数）；
        ///  · 单选取目标（触发/事务卡）→ 重新高亮 `_activationLegalCardUids` 与地区槽。
        /// </summary>
        private void ReapplyLocalSelectionHighlights()
        {
            // 【2026-10-19·cat-1 调度】快照重建会 `ClearAllUI()` 抹掉手牌高亮，而快照延迟只有 1.5s
            // （玩家在调度时稍微多想一会儿就会被强制应用）⇒ 必须按当前选择补回。
            if (_handPickActive)
            {
                RefreshHandPick();
                return;
            }
            if (_fieldTimeMarkers != null)
            {
                RefreshFieldTimeMarkers();
                return;
            }
            if (_onlineMultiPickActive)
            {
                RefreshOnlineMultiPick();
                return;
            }
            // 【2026-10-27·遏制分配】快照重建会重建地区槽节点（`_areaSlots`）并清掉高亮/点击绑定，
            // 而遏制是"多点选"决策 ⇒ 必须按当前 `_allocAssigned` 重新施加（否则"窗口开着但点不了地区"）。
            if (_allocRequest != null)
            {
                RefreshOnlineAreaAllocation();
                return;
            }
            if (!_activationTargetActive) return;
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (_activationLegalCardUids.Contains(ui.Instance.UID)) ui.SetTargetHighlight(true);
            }
            HighlightOnlineCouncilTargets(true);
            ApplyOnlineAreaHighlights();
            GD.Print($"[ArenaOl] 快照重建后已补回选目标高亮（卡 {_activationLegalCardUids.Count}、地区 {_activationLegalAreaUids.Count}）");
        }

        /// <summary>
        /// 联机费用池（对标单机 `Arena.RefreshOneAssetLabel`）：写入 `PlayerXArea/AssetContainer/AssetLabel` 三行
        /// （费用：可用/总 + 颜色忠诚 + 领域忠诚）。
        /// - 可用费用取快照权威值 `PlayerSnapshot.AvailableMana`（含 K19 临时费用；客户端重算只数未横置资产，会少算）；
        /// - 总费用＝客户端投影资产区张数；
        /// - 忠诚由客户端投影 `PlayerManager`（已注入 `ClientZoneManager`）按资产区实时计算，口径与单机一致。
        /// </summary>
        private void RefreshOnlineAssetLabels(GameSnapshot snap)
        {
            var zone = _matchClient?.ClientZoneManager;
            var pm = _matchClient?.ClientPlayerManager;
            if (zone == null || pm == null) return;

            // 【P1】视角归一：标签跟着"它所在的界面槽位"走
            RefreshOneOnlineAssetLabel(AssetLabelCtr(1), 1, snap, zone, pm);
            RefreshOneOnlineAssetLabel(AssetLabelCtr(2), 2, snap, zone, pm);
        }

        private void RefreshOneOnlineAssetLabel(Label label, int playerId, GameSnapshot snap,
            ZoneManager zone, PlayerManager pm)
        {
            if (label == null) return;

            int available = pm.GetAvailableMana(playerId);
            int temporary = pm.GetTemporaryMana(playerId);
            if (snap?.Players != null)
            {
                var psnap = snap.Players.Find(p => p != null && p.PlayerId == playerId);
                if (psnap != null)
                {
                    available = psnap.AvailableMana;      // 快照权威值优先（含临时费用）
                    temporary = psnap.TemporaryMana;      // 【2026-10-30】临时费用单列，用于"右侧额外显示"
                }
            }
            int total = zone.GetZoneCards(CardZone.AssetZone, playerId).Count;
            // 【2026-10-30 用户口径】分子**不含**临时费用：`费用：未横置资产/总资产`，
            // 临时费用另起一行右移显示（`临时+N`，为 0 时不显示）。规则判定仍用含临时的 `AvailableMana`，
            // 这里只是把两笔账在视觉上分开（否则"横置取费"后分子+1、右侧又+1，看起来像重复计数）。
            int untapped = Mathf.Max(0, available - temporary);
            // 【2026-10-20·用户口径】费用池文案改封/附同款角标风格（与单机 Arena 同一口径）
            string firstLine = $"费用：{Script.IO.WebSafeText.Int(untapped)}/{Script.IO.WebSafeText.Int(total)}";
            // 【2026-11-20】费用行仍由原 Label 渲染（临时费用子标签定位逻辑不动）；
            // 忠诚两行改用 RichTextLabel：[img] 把颜色/领域**中文名替换为图标**（用户明确"替换，不是写在文字前面"）。
            label.Text = firstLine;
            RefreshTempManaLabel(label, firstLine, temporary);
            RefreshLoyaltyIcons(label, pm.GetColorLoyalty(playerId), pm.GetDomainLoyalty(playerId));
        }

        /// <summary>
        /// 【2026-11-20】忠诚显示：**一行**「忠诚：」+ 一串「图标 数字」单元，过长自动折行。
        ///
        /// 演进：
        ///   · 初版两行（颜色忠诚 / 领域忠诚）＋中文名，超框；
        ///   · 上一轮把中文名换成 [img] BBCode（RichTextLabel）；
        ///   · 本轮（用户口径）删掉「颜色」「领域」两个限定词、两行并成一行，并**要求折行不得拆开
        ///     「图标 + 紧随其后的数字」**。BBCode 的自动换行由 TextServer 按 Unicode 断行规则决定，
        ///     图标（对象替换字符）与数字之间是合法断点 ⇒ 会把「🟡 / 8」拆到两行，做不到这条硬约束。
        ///
        /// 故改用 `HFlowContainer` + 每个单元一个 `HBoxContainer`（图标 TextureRect + 数字 Label）：
        /// 折行只发生在**单元之间**（flow 的子节点是原子的），图标天然紧挨数字。
        /// 宽度＝费用 Label 的宽度（400），高度按实际行数回写（不裁剪、不用 FitContent）。
        /// 幂等：节点已存在则只更新尺寸/内容；内容签名没变就一个子节点都不重建（每次快照都会调到这里）。
        /// </summary>
        private static void RefreshLoyaltyIcons(Label host,
            System.Collections.Generic.Dictionary<CardColor, int> colors,
            System.Collections.Generic.Dictionary<MagicDomain, int> domains)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return;
            var parent = host.GetParent();
            if (parent == null) return;

            const string nodeName = "LoyaltyFlow";
            var flow = parent.GetNodeOrNull<HFlowContainer>(nodeName);
            if (flow == null)
            {
                // 旧版是 RichTextLabel（同名节点）。同类型才复用，异类型先摘再删，避免残留两份。
                var stale = parent.GetNodeOrNull<Control>(nodeName);
                if (stale != null) { parent.RemoveChild(stale); stale.QueueFree(); }

                flow = new HFlowContainer
                {
                    Name = nodeName,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                flow.AddThemeConstantOverride("h_separation", 8);
                flow.AddThemeConstantOverride("v_separation", 2);
                float lineH = CardBadgeStyle.BadgeFontSize + 4f;
                flow.Position = new Vector2(host.OffsetLeft, host.OffsetTop + lineH);
                parent.AddChild(flow);
            }

            // 宽度跟着费用 Label 走（视图镜像/缩放后 host.Size 可能变；每次刷新都对齐一次）。
            float width = host.Size.X > 40f ? host.Size.X : 400f;
            var items = ArenaTexts.LoyaltyItems(colors, domains);

            // 内容签名：数量 + 每项「种类/枚举值/点数」。没变就只校准尺寸，绝不重建子节点。
            var sig = new System.Text.StringBuilder();
            sig.Append(Script.IO.WebSafeText.Int((int)width)).Append('|');
            for (int i = 0; i < items.Count; i++)
                sig.Append(items[i].IsColor ? 'c' : 'd')
                   .Append(Script.IO.WebSafeText.Int(items[i].Value)).Append(':')
                   .Append(Script.IO.WebSafeText.Int(items[i].Count)).Append(' ');
            string signature = sig.ToString();

            if (flow.HasMeta("sig") && string.Equals((string)flow.GetMeta("sig"), signature,
                    System.StringComparison.Ordinal))
            {
                LayoutLoyaltyFlow(flow, width);
                return;
            }
            flow.SetMeta("sig", signature);

            // 重建：红线——先 RemoveChild 再 QueueFree（QueueFree 只到帧末，留着会继续参与本轮布局）
            var olds = new System.Collections.Generic.List<Node>();
            foreach (Node ch in flow.GetChildren()) olds.Add(ch);
            for (int i = 0; i < olds.Count; i++)
            {
                flow.RemoveChild(olds[i]);
                olds[i].QueueFree();
            }

            // 行首「忠诚：」——**只此一处**出现中文，颜色/领域名一律不落文字
            var title = new Label
            {
                Text = ArenaTexts.LoyaltyPrefix,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                VerticalAlignment = VerticalAlignment.Center,
            };
            flow.AddChild(title);

            for (int i = 0; i < items.Count; i++)
            {
                var tex = ArenaTexts.LoyaltyIcon(items[i]);
                if (tex == null) continue;   // 图元缺失：宁可不显示，也不回落中文名（与"替换"口径一致）

                var cell = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                cell.AddThemeConstantOverride("separation", 1);   // 图标紧贴数字
                cell.AddChild(DeckFilterIcons.MakeRect(tex));
                var num = new Label
                {
                    Text = Script.IO.WebSafeText.Int(items[i].Count),
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                cell.AddChild(num);
                flow.AddChild(cell);
            }

            LayoutLoyaltyFlow(flow, width);
        }

        /// <summary>
        /// 按可用宽度**自己算**折行后的行数并回写高度：HFlowContainer 的最小高度依赖自身宽度，
        /// 刚设完宽度量到的是上一帧的值（本仓 `DeckBuilder.FlowWrappedHeight` 同款坑）。
        /// 这里只用于给节点一个正确的高度（没有裁剪，算偏了也不会丢内容，只是不精确）。
        /// </summary>
        private static void LayoutLoyaltyFlow(HFlowContainer flow, float width)
        {
            if (flow == null || !GodotObject.IsInstanceValid(flow)) return;
            float hSep = flow.GetThemeConstant("h_separation");
            float vSep = flow.GetThemeConstant("v_separation");
            float lineW = 0f, lineH = 0f, total = 0f;
            bool first = true;
            foreach (Node n in flow.GetChildren())
            {
                if (n is not Control c || !c.Visible) continue;
                Vector2 ms = c.GetCombinedMinimumSize();
                if (!first && lineW + hSep + ms.X > width)
                {
                    total += lineH + vSep;
                    lineW = ms.X;
                    lineH = ms.Y;
                }
                else
                {
                    lineW = first ? ms.X : lineW + hSep + ms.X;
                    if (ms.Y > lineH) lineH = ms.Y;
                }
                first = false;
            }
            total += lineH;
            if (total <= 0f) total = DeckFilterIcons.DisplayPixels;
            flow.Size = new Vector2(width, total);
        }

        /// <summary>
        /// 【2026-10-30】在「费用：可用/总」**第一行右侧**显示临时费用（`临时+N`）；为 0 时隐藏整条。
        /// 实现＝在费用标签下挂一个子 `Label`（跟随父标签一起被视角镜像/布局），每次刷新按"第一行文字宽度"定位。
        /// 刻意**不改** `ArenaTexts.FormatCostPoolText` 的三行文案格式（该格式被多处测试逐字断言）。
        /// </summary>
        private static void RefreshTempManaLabel(Label host, string firstLineText, int temporary)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return;
            var temp = host.GetNodeOrNull<Label>("TempManaLabel");
            if (temporary <= 0)
            {
                if (temp != null) temp.Visible = false;
                return;
            }
            if (temp == null)
            {
                temp = new Label
                {
                    Name = "TempManaLabel",
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    // 作为费用标签的子节点：随父标签一起被视角镜像，绘制顺序天然压在父标签文字之后，
                    // **不要**改成绝对层（父标签本身 z_index=650 且 z_as_relative=false，改绝对层反而可能被卡片压住）。
                };
                host.AddChild(temp);
            }
            CardBadgeStyle.Apply(temp, CardBadgeStyle.BadgeFontSize, CardBadgeStyle.BadgeOutline,
                new Color(0.62f, 0.92f, 1f), false);
            temp.Text = $"临时+{temporary}";
            // 紧贴第一行文字右侧（Label 无内边距，子节点坐标即"文字左上角"为原点）
            var font = host.GetThemeFont("font");
            float w = font != null
                ? font.GetStringSize(firstLineText, HorizontalAlignment.Left, -1, CardBadgeStyle.BadgeFontSize).X
                : 0f;
            temp.Position = new Vector2(w + 8f, 0f);
            temp.Visible = true;
        }

        /// <summary>争夺区已渲染卡数（诊断日志用）。</summary>
        private int CountAllAreaCards()
        {
            int n = 0;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                n += slot.Player1Area?.GetChildCount() ?? 0;
                n += slot.Player2Area?.GetChildCount() ?? 0;
            }
            return n;
        }

        /// <summary>
        /// 联机「可发动」高亮：**优先读服务端下发的合法性投影**（`GameViewSnap.ActivatableUids`，
        /// 由服务端用 `ActivateEligibility.CanActivate` 算出），客户端不再自行拼输入判定；
        /// 无投影（旧服务端/测试路径）时退回调用**同一份规则函数**本地求值。
        /// 两条路都指向同一实现，配合 P0/P1 的输入补齐（本局 PlayerManager / 静止标记 / 运行时授予已投影），
        /// 客户端与服务端从此同解。
        /// </summary>
        private void RefreshActivateHighlights()
        {
            var zone = _matchClient?.ClientZoneManager;
            var cardMgr = _matchClient?.ClientCardManager;
            var turn = _matchClient?.ClientTurnManager;
            var player = _matchClient?.ClientPlayerManager;
            if (zone == null || cardMgr == null || turn == null || player == null) return;

            foreach (var view in _mirrorUids.Keys)
                if (view is CardUI mirror && mirror.Instance is { IsHidden:false } instance &&
                    _gridViews.GetValueOrDefault(instance.UID) != mirror)
                    mirror.SetActivatableHighlight(IsCardActivatableForUi(instance));
            // 【2026-10 用户口径·JC085·联机】**墓地行动**卡的高亮：与单机同一门禁
            // （`TurnManager.CanPlayFromGraveyardNow`，喂**快照投影**态）＋"服务端投影里该卡是可打出源"
            // （`GameViewSnap.PlayTargets` 含 SourceUid ⇒ 服务端认可"就是其在你的手上一样"）。
            foreach (var inst in zone.GetGraveyardCards(0))
            {
                if (inst == null || inst.IsHidden) continue;
                if (inst.ControllerId != _viewSeat) continue;
                if (!_graveyardCardUIMap.TryGetValue(inst.UID, out var ui)) continue;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                ui.SetActivatableHighlight(IsCardActivatableForUi(inst));
            }
            RefreshCues();
        }

        /// <summary>
        /// 【2026-10-19 用户口径·"hover 展开的卡片区域，效果可激活时高亮要正常显示"】
        /// 联机版**唯一判定**（场上绿框 ↔ hover 展开面板绿框同源）：
        ///  · 墓地 → 服务端投影认可"该卡是合法打出源" + `CanPlayFromGraveyardNow`（快照投影态）；
        ///  · 争夺区 / 结附区（含结附或封印于卡、秘社的成员）→ `IsActivatableForClient`（投影优先）；
        ///  · 其它区域 → 不参与。
        /// </summary>
        private bool IsCardActivatableForUi(CardInstance inst)
        {
            if (inst == null || inst.IsHidden) return false;
            if (inst.CurrentZone.IsGraveyardLike())
            {
                if (inst.ControllerId != _viewSeat) return false;
                if (ActivateEligibility.HasGraveyardScopedActivation(inst) && IsActivatableForClient(inst))
                    return true;
                if (!IsGraveyardPlaySource(inst)) return false;
                bool projected = ClientLegalityView?.PlayTargets?.Exists(x => x != null && x.SourceUid == inst.UID) == true;
                var turn = _matchClient?.ClientTurnManager;
                // 投影里在 `GraveyardPlayUids` ⇒ 来源资格由服务端判定（客户端没有 EffectEngine）。
                bool viewAuthorized = ClientLegalityView?.GraveyardPlayUids?.Contains(inst.UID) == true;
                return projected && turn != null && turn.CanPlayFromGraveyardNow(inst, out _, viewAuthorized);
            }
            if (inst.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone or CardZone.SealedZone or CardZone.AssetZone)
                return IsActivatableForClient(inst);
            return false;
        }

        /// <summary>服务端为本客户端下发的合法性投影（随最近一次快照；null=未下发）。</summary>
        private Script.Net.GameViewSnap ClientLegalityView => _matchClient?.LastSnapshot?.View;

        private bool IsPaidRevealBlockedForClient(CardInstance inst)
            => inst != null && inst.ControllerId == _viewSeat
                && ClientLegalityView?.PaidRevealBlockedUids?.Contains(inst.UID) == true;

        /// <summary>某张场上卡此刻是否"可发动"（投影优先，退回同一规则函数）。</summary>
        private bool IsActivatableForClient(CardInstance inst)
        {
            if (inst == null) return false;
            var view = ClientLegalityView;
            if (view != null) return view.ActivatableUids != null && view.ActivatableUids.Contains(inst.UID);
            return ActivateEligibility.CanActivate(inst, _matchClient?.ClientTurnManager,
                _matchClient?.ClientPlayerManager, _matchClient?.ClientCardManager);
        }

        /// <summary>某张卡作为打出目标是否合法（投影优先，退回同一规则函数）。</summary>
        private bool IsLegalPlayTargetForClient(CardInstance src, CardInstance tgt)
        {
            if (src == null || tgt == null) return false;
            var view = ClientLegalityView;
            var entry = view?.PlayTargets?.Find(x => x != null && x.SourceUid == src.UID);
            if (entry != null) return entry.TargetUids.Contains(tgt.UID);
            // 无投影 / 该来源不在服务端手牌投影中（异常竞态）→ 退回调用同一份规则函数本地求值
            return _matchClient?.ClientCardManager?.IsLegalPlayTarget(src, tgt) == true;
        }

        /// <summary>重建双方玩家牌库：用 DeckZone 组件显示卡背堆叠 + 数量（与单机一致）。
        /// 牌库数据在客户端投影 DeckManager（ZoneManager.GetZoneCards(Deck) 恒空）。</summary>
        private void RebuildDecks()
        {
            var deckMgr = _matchClient?.ClientDeckManager;
            if (deckMgr == null) return;
            var d1 = deckMgr.GetDeckPlayer1();
            var d2 = deckMgr.GetDeckPlayer2();
            int c1 = d1?.Count ?? 0;
            int c2 = d2?.Count ?? 0;

            // 【2026-11-07·R2-1】牌库卡背是**纯装饰**：`Setup(null)`、恒背面、无 uid、`ProcessMode=Disabled`、
            // 不可拖拽 —— 卡库里具体是哪几张牌对画面**没有任何影响**，只有**张数**决定错位叠放的形状。
            // 所以张数没变就整段跳过。
            //
            // 🔴 为什么这条值这么大：`OnlineDeckZone.Initialize` 是"每张牌一个 `CardUI` 实例"，
            // 两个牌库合起来约 100 个节点，而它**每份快照都重来一遍**（`ClearAllUI` 明确不碰牌库子节点，
            // 释放/重建全由本方法负责）。`--wp-timing2` 实测：一次重建 1774ms 里 **牌库 1330ms（75%）**，
            // 玩家区 300ms、地区 30ms、ArrangeAll 25ms、清空 0ms。
            //
            // 安全性：`ClearAllUI` 的注释明确写着"牌库/世界牌库由对应组件 Initialize 时自建/自清"，
            // 它不会释放这些子节点；而"张数没变"时它们本来就与目标形态逐像素一致。
            // 兜底：若子节点数量与期望不符（换视角/换局/被别处清过），照样重建。
            // 🔴 必须按 `DeckZoneOf`（视角归一后的**目标**面板）比，不能按字段 `_p1DeckZone`：
            // 切视角后 P1 的牌库画在另一个面板上，比错了会永远"看似相符"而漏建。
            if (c1 == _lastDeckCount1 && c2 == _lastDeckCount2
                && DeckBacksMatch(DeckZoneOf(1), c1) && DeckBacksMatch(DeckZoneOf(2), c2))
                return;
            _lastDeckCount1 = c1;
            _lastDeckCount2 = c2;

            // 【4-1b·2026-11-13】张数变了不再整段重建：`AdjustTo` 只新建/释放差的那几个节点。
            // 依据：`--wp-timing2` 实测一次重建中位 226ms 里**牌库占 ≈55%（244~268ms）**，两个牌库约 90 个
            // `CardUI` 卡背，而抽一张只该新建 1 个 —— "张数不变即跳过"在抽牌/出牌（每回合都发生）时必然失效。
            // 兜底在 `AdjustTo` 内部：容器里的 `CardUI` 子节点数与组件记录不符（换视角/换局/被别处清过）
            // ⇒ 自动退回全量 `Initialize`。
            DeckZoneOf(1)?.AdjustTo(c1, _cardUIScene);
            DeckZoneOf(2)?.AdjustTo(c2, _cardUIScene);
        }

        /// <summary>牌库面板当前的卡背节点数是否就是 `expect`（`null` 组件按 0 处理）。</summary>
        private static bool DeckBacksMatch(OnlineDeckZone zone, int expect)
            => zone == null || !GodotObject.IsInstanceValid(zone) || zone.Count == expect;

        /// <summary>上一次重建时两个牌库的张数（`-1` ＝ 从未建过）。</summary>
        private int _lastDeckCount1 = -1;
        private int _lastDeckCount2 = -1;

        /// <summary>清空 DeckZone 节点下的旧 CardUI 子节点（保留 CountLabel/CardContainer 等静态子节点）。</summary>
        private void ClearDeckChildren(OnlineDeckZone deckZone)
        {
            if (deckZone == null) return;
            foreach (Node child in deckZone.GetChildren())
                if (child is CardUI c && GodotObject.IsInstanceValid(c)) c.QueueFree();
        }

        // 每席独立，明牌只复用同 UID 的手牌，暗牌只复用无实例的卡背。
        private readonly HandPool[] _handPools = { new(), new() };
        // 同一 UID 只在原区域、原座位复用，避免跨区继承事件和交互状态。
        private readonly HandPool[] _gravePools = { new(4), new(4) };
        private readonly List<CardUI> _graveOrder = new();
        private readonly Dictionary<CardUI, string>[] _nextGraveStamps = { new(), new() };
        private sealed class HandPool
        {
            private readonly int _limit;
            private readonly List<CardUI> _idle;
            public HandPool(int limit = 12)
            {
                _limit = limit;
                _idle = new(limit);
            }
            public int Hits, Misses;
            public int Count => _idle.Count;

            public CardUI Rent(CardInstance inst, bool hidden)
            {
                for (int i = _idle.Count - 1; i >= 0; --i)
                {
                    var ui = _idle[i];
                    if (!IsInstanceValid(ui) || ui.IsQueuedForDeletion()) { _idle.RemoveAt(i); continue; }
                    if (hidden ? ui.Instance != null : ui.Instance?.UID != inst.UID ||
                        !ReferenceEquals(ui.Instance.PlayerTemplate, inst.PlayerTemplate)) continue;
                    _idle.RemoveAt(i);
                    Hits++;
                    return ui;
                }
                Misses++;
                return null;
            }

            public void Return(CardUI ui)
            {
                ui.ResetForHandPool();
                if (_idle.Count == _limit)
                {
                    var oldest = _idle[0];
                    _idle.RemoveAt(0);
                    if (IsInstanceValid(oldest)) oldest.QueueFree();
                }
                _idle.Add(ui);
            }

            public void Clear()
            {
                foreach (var ui in _idle)
                    if (IsInstanceValid(ui)) ui.Free();
                _idle.Clear();
            }
        }

        // 优先保留容器内未换区的节点。
        // 先按引用摘掉旧映射，避免后处理的来源区误删已在目标区登记的同 UID 新节点。
        // Web only fills this reserve on light frames. These nodes have never
        // been bound to a card. The arena owns them even if the match exits.
        private Control _cardReserve;
#if GODOT_WEB
        private void PrepareSpareCard(ulong start)
        {
            if (!_partHistoryReady || GameInitializer.ProjectedThisFrame || _matchResultShown ||
                Time.GetTicksUsec() - start >= 2000) return;
            if (_snapshotQueue.HasPending)
            {
                // A flight can hold the next UI update. Only prepare rows already
                // required by the waiting stack, never speculate during a drain.
                int growth = (_snapshotQueue.Latest?.Stack?.Count ?? 0) - _stackRows.Count;
                if (growth > 0 && _stackEntryScene != null &&
                    (_stackReserve?.GetChildCount() ?? 0) < Math.Min(3, growth))
                {
                    PrepareStackRow();
                    return;
                }
                // 动画阻塞刷新期间按待应用快照补足墓地新增卡。每帧最多一个，不延迟投递。
                int spare = _cardReserve?.GetChildCount() ?? 0;
                if (_cardUIScene != null && spare < 8 && _snapshotQueue.Latest?.Zones is { } zones)
                {
                    int needed = 0;
                    foreach (var row in zones)
                    {
                        if (row == null || !row.Zone.IsGraveyardLike() || string.IsNullOrEmpty(row.Uid) ||
                            _graveyardCardUIMap.ContainsKey(row.Uid)) continue;
                        if (++needed <= spare) continue;
                        ReserveCard();
                        break;
                    }
                }
                return;
            }
            if (_cardUIScene != null && (_cardReserve?.GetChildCount() ?? 0) < 6) ReserveCard();
        }

        internal void AdoptOpeningCards(Control reserve)
        {
            if (reserve == null) return;
            _cardReserve = reserve;
            AddChild(reserve);
        }

        // The reserve contains only unbound rows. Retired rows may still have
        // animation callbacks or pending art, so they never enter this reserve.
        private Control _stackReserve;
        private void PrepareStackRow()
        {
            if (_stackReserve == null)
            {
                _stackReserve = new Control { Visible = false, ProcessMode = ProcessModeEnum.Disabled,
                    MouseFilter = MouseFilterEnum.Ignore };
                AddChild(_stackReserve);
            }
            _stackReserve.AddChild(_stackEntryScene.Instantiate<StackEntryUI>());
        }

        private void ReserveCard()
        {
            if (_cardReserve == null)
            {
                _cardReserve = new Control { Visible = false, ProcessMode = ProcessModeEnum.Disabled,
                    MouseFilter = MouseFilterEnum.Ignore };
                AddChild(_cardReserve);
            }
            var card = _cardUIScene.Instantiate<CardUI>();
            _cardReserve.AddChild(card);
            card.PrepareBattlePlate();
        }
#endif
        private CardUI NewBattleCard()
        {
            if (_cardReserve == null || _cardReserve.GetChildCount() == 0)
                return _cardUIScene.Instantiate<CardUI>();
            var card = _cardReserve.GetChild<CardUI>(-1);
            _cardReserve.RemoveChild(card);
            return card;
        }

        private sealed class PlayerCards
        {
            private readonly Control _parent;
            private readonly Dictionary<string, CardUI> _previous = new();
            private readonly HashSet<CardUI> _unused = new();
            private readonly ArenaOl _arena;
            private int _nextIndex;
            private readonly HandPool _pool;
            private readonly List<UiFadeJob> _fades;

            public PlayerCards(Control parent, Dictionary<string, CardUI> map, ArenaOl arena, List<CardUI> attachments = null,
                HandPool pool = null, List<UiFadeJob> fades = null)
            {
                _pool = pool;
                _fades = fades;
                _parent = parent;
                _arena = arena;
                foreach (var child in parent.GetChildren())
                {
                    if (child is not CardUI card) { _nextIndex++; continue; }
                    if (attachments?.Contains(card) != true) _unused.Add(card);
                }
                foreach (var pair in map)
                    if (_unused.Contains(pair.Value)) _previous.Add(pair.Key, pair.Value);
                foreach (var uid in _previous.Keys) map.Remove(uid);
            }

            public CardUI Take(CardInstance inst, bool hidden = false)
            {
                if (_previous.Remove(inst.UID, out var ui) && !ui.IsQueuedForDeletion()
                    && ReferenceEquals(ui.Instance, hidden ? null : inst))
                {
                    _unused.Remove(ui);
                    ui.Visible = true;
                    // 翻面期间保留动画亮度。
                    if (!ui.IsFlipping) ui.Modulate = Colors.White;
                    if (ui.CollapseScale != 1f) ui.ResetCollapseScale();
                    if (ui.IsSelected) ui.SetSelected(false);
                    if (_pool == null) CardCountBadge.Clear(ui);
                }
                else
                {
                    ui = _pool?.Rent(inst, hidden) ??
#if GODOT_WEB
                        (hidden ? CardUI.CreateHiddenHandCard() : _arena.NewBattleCard());
#else
                        _arena.NewBattleCard();
#endif
                    _parent.AddChild(ui);
                }
                // 按快照顺序排列，旧卡可能尚未移除。排完后再清理遗留节点。
#if GODOT_WEB
                ui.AllowMotionSleep = true;
#endif
                if (ui.GetIndex() != _nextIndex) _parent.MoveChild(ui, _nextIndex);
                _nextIndex++;
                return ui;
            }

            public void Finish()
            {
                foreach (var ui in _unused)
                {
                    bool keep = _pool != null && ui.Visible && !ui.IsDragging;
                    if (keep && _fades != null)
                        foreach (var job in _fades)
                            if (job.Node == ui) { keep = false; break; }
                    _parent.RemoveChild(ui);
                    if (ui.IsQueuedForDeletion()) continue;
                    if (keep) _pool.Return(ui);
                    else ui.QueueFree();
                }
            }
        }

        private readonly Dictionary<CardInstance, (int Start, int Length, int Cost)> _pileRanges = new();
        private readonly Dictionary<CardUI, string>[] _shownPiles = { new(), new(), new(), new() };

        private bool BindPileCard(CardUI ui, CardInstance inst, string signature,
            Dictionary<CardUI, string> previous, Dictionary<CardUI, string> updated, bool asset)
        {
            var (start, length, cost) = _pileRanges[inst];
            bool reused = previous.TryGetValue(ui, out string stamp);
            if (!reused || !signature.AsSpan(start, length).SequenceEqual(stamp.AsSpan()))
            {
                // 墓地同样使用本座位快照，不再经 CardUI 回查权威引擎的全场持续效果。
                SetupCardUI(ui, inst, cost);
                stamp = signature.Substring(start, length);
            }
            updated[ui] = stamp;
            ui.SetTapped(asset && inst.IsTapped);
            ui.CanDrag = false;
            return reused;
        }

        private void RebuildGraveyardInto(GraveyardZone graveZone, List<CardInstance> instances, int index, string signature)
        {
            var pool = new PlayerCards(graveZone, _graveyardCardUIMap, this, pool: _gravePools[index], fades: _uiFades);
            var updated = _nextGraveStamps[index];
            updated.Clear();
            var ordered = _graveOrder;
            ordered.Clear();
            foreach (var inst in instances ?? new List<CardInstance>())
            {
                if (inst?.PlayerTemplate == null || inst.IsHidden) continue;
                var ui = pool.Take(inst);
                if (BindPileCard(ui, inst, signature, _shownPiles[index], updated, false))
                    _graveyardCardUIMap[inst.UID] = ui;
                else RegisterGraveyardCardUI(inst, ui);
                ordered.Add(ui);
            }
            _nextGraveStamps[index] = _shownPiles[index];
            _nextGraveStamps[index].Clear();
            _shownPiles[index] = updated;
            pool.Finish();
            graveZone.SetOrderedCards(ordered);
            ordered.Clear();
        }

        private void RebuildAssetsInto(Control container, System.Collections.Generic.List<CardInstance> instances, int index, string signature)
        {
            if (container == null) return;
            var pool = new PlayerCards(container, _cardUIMap, this);
            var updated = new Dictionary<CardUI, string>(instances?.Count ?? 0);
            var cards = new List<Control>(instances?.Count ?? 0);
            foreach (var inst in instances ?? new List<CardInstance>())
            {
                if (inst?.PlayerTemplate == null) continue;
                var ui = pool.Take(inst);
                bool reused = BindPileCard(ui, inst, signature, _shownPiles[index], updated, true);
                ui.SetRestVisualScale(CardZoneScaleAnim.AssetThumbScale);
                if (reused) _cardUIMap[inst.UID] = ui;
                else RegisterOnlineCardUI(inst, ui);
                cards.Add(ui);
            }
            _shownPiles[index] = updated;
            pool.Finish();
            CardLayoutHelper.LayoutStacked(container, cards);
        }

        /// <summary>
        /// 按地区和实际控制者分组。只复用同一半区的角色，跨区移动交给原有姿态动画衔接。
        /// </summary>
        internal int RowLayoutsForTest { get; private set; }
        private readonly HashSet<Control> _dirtyAreaRows = new();
        private readonly Dictionary<Control, Vector2> _rowSizes = new();

        private bool MatchesAreaRow(Control container, List<CardInstance> cards)
        {
            if (!_areaRoleGroups.TryGetValue(container, out var row) || row.Count != cards.Count) return false;
            for (int i = 0; i < row.Count; i++)
            {
                if (row[i] is not CardUI ui || !IsInstanceValid(ui) || ui.IsQueuedForDeletion()
                    || !ReferenceEquals(ui.Instance, cards[i]) || ui.GetParent() != container
                    || !_cardUIMap.TryGetValue(cards[i].UID, out var mapped) || mapped != ui) return false;
            }
            return true;
        }

        private void RebuildAreaZoneCards(List<CardInstance> areaZoneCards, string signature)
        {
            var groups = new Dictionary<Control, List<CardInstance>>();
            var pools = new Dictionary<Control, PlayerCards>();
            var updated = new Dictionary<CardUI, FieldStamp>(areaZoneCards?.Count ?? 0);
            if (areaZoneCards != null)
                foreach (var inst in areaZoneCards)
                {
                    if (inst?.PlayerTemplate == null || string.IsNullOrEmpty(inst.ZoneDetailId)) continue;
                    var slot = _areaSlots.Find(s => s != null && s.AreaUID == inst.ZoneDetailId);
                    if (slot == null) continue;
                    var container = AreaHalf(slot, SeatForAreaHalf(inst));
                    if (container == null) continue;
                    if (!groups.TryGetValue(container, out var list)) groups[container] = list = new();
                    list.Add(inst);
                }

            // Unmap all departing rows before binding arrivals, including a swap
            // between two areas or the last card leaving a row.
            foreach (var pair in _areaRoleGroups)
            {
                var container = pair.Key;
                if (!IsInstanceValid(container) || container.IsQueuedForDeletion()) continue;
                if (groups.TryGetValue(container, out var cards) && MatchesAreaRow(container, cards)) continue;
                pools[container] = new PlayerCards(container, _cardUIMap, this, _attachSealUis);
                _dirtyAreaRows.Add(container);
            }
            foreach (var pair in pools) _areaRoleGroups.Remove(pair.Key);
            foreach (var pair in groups)
            {
                var container = pair.Key;
                bool same = _areaRoleGroups.TryGetValue(container, out var row);
                PlayerCards pool = null;
                if (!same)
                {
                    if (!pools.TryGetValue(container, out pool))
                        pools[container] = pool = new PlayerCards(container, _cardUIMap, this, _attachSealUis);
                    _areaRoleGroups[container] = row = new List<Control>(pair.Value.Count);
                    _dirtyAreaRows.Add(container);
                }
                for (int i = 0; i < pair.Value.Count; i++)
                {
                    var inst = pair.Value[i];
                    var ui = same ? (CardUI)row[i] : pool.Take(inst);
                    if (!same) row.Add(ui);
                    if (ui.IsTapped != inst.IsTapped) _dirtyAreaRows.Add(container);
                    bool faceChanged = BindFieldCard(ui, inst, signature, _shownField, updated);
                    if (faceChanged) _dirtyAreaRows.Add(container);
                    if (inst.IsHidden)
                    {
                        ui.SetPaidRevealBlocked(false);
                        ui.SetActivatableHighlight(false);
                    }
                }
            }
            foreach (var pool in pools.Values) pool.Finish();
            _shownField = updated;
        }

        // ==================== P2：四区域 UI / 堆叠 / 势力标记 / 剩余交互 ====================

        /// <summary>重建双方秘社区（CouncilZone）：用 CouncilCardUI 显示秘社卡（正面、横置同步）。</summary>
        private void RebuildCouncils(GameSnapshot snap)
        {
            if (_councilUIScene == null) return;
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return;

            // 先移除旧映射，两边都处理完才释放未复用的节点，避免换位时误删新绑定。
            var previous = new Dictionary<string, CouncilCardUI>(_councilCardUIMap);
            _councilCardUIMap.Clear();
            for (int p = 1; p <= 2; p++)
            {
                var container = CouncilCtr(p);
                if (container == null) continue;
                var cards = new List<Control>();
                foreach (var inst in zone.GetZoneCards(CardZone.CouncilZone, p))
                {
                    if (inst?.CouncilTemplate == null) continue;
                    if (previous.TryGetValue(inst.UID, out var ui) && IsInstanceValid(ui) &&
                        !ui.IsQueuedForDeletion() && ui.GetParent() == container &&
                        ReferenceEquals(ui.Instance, inst) && ui.BoundTemplateUid == inst.CouncilTemplate.UID)
                    {
                        previous.Remove(inst.UID);
                        ui.SetInverted(inst.IsTransformed);
                    }
                    else
                    {
                        ui = _councilUIScene.Instantiate<CouncilCardUI>();
                        container.AddChild(ui);
                        ui.Setup(inst);
                        ui.CouncilDoubleClicked += OnCouncilDoubleClicked;
                    }
                    ui.SetTapped(inst.IsTapped);
                    CardBadges.ApplyFor(ui, inst);
                    _councilCardUIMap[inst.UID] = ui;
                    cards.Add(ui);
                }
                // 与单机 Arena 一致：经共享排版设置位置/尺寸/枢轴/TargetPosition（全局），
                // 否则 CouncilCardUI._Process 会把卡平滑拉向"本地坐标被当作全局坐标"的屏幕左上角。
                CardLayoutHelper.LayoutCardsEvenly(container, cards);
                int restMarks = snap.CoreRestMarks != null && snap.CoreRestMarks.TryGetValue(p, out var rest) ? rest : 0;
                RebuildCoreArea(container, HandCtr(p), snap.CoreAreaPlayers?.Contains(p) == true,
                    zone.GetZoneCards(CardZone.CoreZone, p), restMarks);
            }
            foreach (var ui in previous.Values)
            {
                if (!IsInstanceValid(ui)) continue;
                ui.CouncilDoubleClicked -= OnCouncilDoubleClicked;
                ui.GetParent()?.RemoveChild(ui);
                ui.QueueFree();
            }
        }

        private void RebuildCoreArea(Control council, Control hand, bool present, List<CardInstance> cards,
            int restMarks)
        {
            if (council.GetNodeOrNull<Control>("CoreArea") is Control old)
            {
                foreach (var slot in old.GetChildren()) UnmapCardsIn(slot);
                council.RemoveChild(old);
                old.QueueFree();
            }
            float defaultHandLeft = hand == _p1Hand ? _p1DefaultHandLeft : _p2DefaultHandLeft;
            if (!present)
            {
                if (hand != null) hand.OffsetLeft = defaultHandLeft;
                return;
            }

            const float gap = 8;
            var cardSize = new Vector2(CouncilCardUI.CARD_WIDTH, CouncilCardUI.CARD_HEIGHT);
            // 先摆好槽位再计算卡片的全局归位目标，避免 Container 在延迟排版时移动它。
            var strip = new Control
            {
                Name = "CoreArea",
                Position = new Vector2(council.Size.X + gap, 0),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            council.AddChild(strip);
            var region = CreateCoreAreaCard();
            strip.AddChild(region);
            region.Size = cardSize;
            if (restMarks > 0)
            {
                var indicator = new CounterGlyph
                {
                    Name = "CoreRest", Position = new Vector2(4, cardSize.Y - 40),
                    Size = new Vector2(cardSize.X - 8, 32)
                };
                region.AddChild(indicator);
                indicator.Bind(GameMarkers.Rest, restMarks, 32, indicator.Size.X);
            }
            float nextSlotX = cardSize.X + gap;
            foreach (var core in cards)
            {
                if (core?.PlayerTemplate == null || _cardUIScene == null) continue;
                var slot = new Control
                {
                    Position = new Vector2(nextSlotX, 0),
                    Size = cardSize,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                strip.AddChild(slot);
                nextSlotX += cardSize.X + gap;
                var ui = _cardUIScene.Instantiate<CardUI>();
                slot.AddChild(ui);
                SetupCardUI(ui, core);
                ui.SetRestVisualScale(cardSize.X / CardLayoutHelper.CARD_WIDTH);
                ui.CardDragStarted += card => _historyDragSource = card;
                ui.CardDragEnded += OnCoreCardDragEnded;
                RegisterOnlineCardUI(core, ui);
                CardLayoutHelper.PlaceCardInContainer(slot, ui, 0, 0);
            }

            float stripWidth = Mathf.Max(nextSlotX - gap, cardSize.X * 2 + gap);
            strip.Size = new Vector2(stripWidth, cardSize.Y);
            if (hand != null) hand.OffsetLeft = Mathf.Max(defaultHandLeft, council.OffsetRight + stripWidth + gap * 2);
        }

        private void RefreshCorePlayPermissions(List<string> playableUids)
        {
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return;
            // 让过只改变出牌许可。保留原节点、归位目标和悬浮预览。
            foreach (var core in zone.GetZoneCards(CardZone.CoreZone, _viewSeat))
            {
                var ui = FindCardUiByUid(core.UID);
                if (ui == null) continue;
                bool canDrag = IsLocalPlayer(core.ControllerId) && playableUids?.Contains(core.UID) == true;
                if (!canDrag && ui.IsDragging) ui.CancelDrag();
                ui.CanDrag = canDrag;
            }
        }

        private void OnCoreCardDragEnded(CardUI ui, Vector2 _)
        {
            HealStaleLocalModalFlag();
            var core = ui?.Instance;
            if (_activationSelectionBusy || _noticeWindowOpen || _maskMode != MaskMode.None || core == null
                || core.CurrentZone != CardZone.CoreZone || core.ControllerId != _actingSeat
                || ClientLegalityView?.CorePlayUids?.Contains(core.UID) != true) return;

            var dropCenter = ui.GetVisualGlobalRect().GetCenter();
            var areaUid = FindOwnAreaUidAt(dropCenter, includeAreaCard: true);
            if (!string.IsNullOrEmpty(areaUid)) SendPlayIntent(ui, dropCenter, PlayerIntent.Kind.PlayCard, core.UID, areaUid, "");
        }

        private static TextureRect CreateCoreAreaCard()
        {
            const string templateUid = "TK011_xiugesidehexinqu";
            var image = new TextureRect
            {
                Name = "CoreAreaCard",
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(CouncilCardUI.CARD_WIDTH, CouncilCardUI.CARD_HEIGHT),
                MouseFilter = MouseFilterEnum.Pass,
            };
            CardArtStore.Bind(image, CardArtPath.ForPlayer(templateUid));
            var template = Script.IO.CardTemplateLookup.ResolveByUid(templateUid);
            if (template != null)
            {
                image.MouseEntered += () => CardPreviewBus.RequestHover(image, template, image.GetGlobalRect(), PreviewSide.Right);
                image.MouseExited += () => CardPreviewBus.EndHover(image);
                image.TreeExiting += () =>
                {
                    if (ReferenceEquals(CardPreviewBus.Overlay?.CurrentOwner, image)) CardPreviewBus.HideAll();
                };
            }
            return image;
        }

        // 折叠卡只在同一宿主、同一容器内复用，换宿主沿用新建节点的动画路径。
        private Dictionary<CardInstance, CardUI> TakePreviousAttachments()
        {
            var previous = new Dictionary<CardInstance, CardUI>();
            if (_attachSealUis.Count == 0) return previous;
            UnmapValues(_cardUIMap, _attachSealUis);
            foreach (var old in _attachSealUis)
            {
                if (!GodotObject.IsInstanceValid(old) || old.IsQueuedForDeletion()) continue;
                if (old.Instance == null || !previous.TryAdd(old.Instance, old))
                    RetireAttachment(old);
            }
            _attachSealUis.Clear();
            return previous;
        }

        private void RetireAttachment(CardUI old)
        {
            _uiFades.RemoveAll(job => job.Node == old);
            old.GetParent()?.RemoveChild(old);
            old.QueueFree();
        }

        /// <summary>重建附属/封印区（AttachedZone / SealedZone）：挂到宿主卡同容器并相对宿主对齐。
        /// 全量重建语义：宿主卡已由 RebuildAreaZoneCards / RebuildCouncils 先行渲染，此处只补附属/封印卡。
        /// 注意：必须"先 AddChild 再 Setup"（Setup 在 AddChild 前会被 _Ready 的默认 SetFace(false) 覆盖成卡背）。</summary>
        private Dictionary<Control, List<Control>> _directRows = new();
        private void ForgetRow(Control container)
        {
            if (container == null) return;
            _areaRoleGroups.Remove(container);
            _rowSizes.Remove(container);
            _directRows.Remove(container);
            _dirtyAreaRows.Remove(container);
        }

        private void RebuildAttachmentsAndSeals(string signature)
        {
            var shown = _shownAttachments;
            _shownAttachments = new();
            var zone = _matchClient?.ClientZoneManager;
            var previous = TakePreviousAttachments();
            if (zone == null)
            {
                foreach (var old in previous.Values) RetireAttachment(old);
                return;
            }

            var cards = new System.Collections.Generic.List<CardInstance>();
            var att = zone.GetZoneCards(CardZone.AttachedZone, 0);
            var seal = zone.GetZoneCards(CardZone.SealedZone, 0);
            if (att != null) cards.AddRange(att);
            if (seal != null) cards.AddRange(seal);

            // 附属于地区/封印于地区的卡：按容器分组，全部渲染后统一与容器内角色卡平铺（CardLayoutHelper 会按 IsTapped 旋转）。
            var areaGroup = new Dictionary<Control, List<Control>>();

            // 结附/封印于"卡"的附属：先只挂载，暂不定位。
            // 【2026-10 修复】原流程在循环中立即按宿主**当时**的 Position 定位，而宿主角色卡可能
            // 在下方 areaGroup 平铺时才被重新排布（地区附属 A 加入序列 ⇒ 角色 B 的 index/Position 变化），
            // 导致附属 C 停在宿主旧位置 ⇒ 相对宿主偏移一个平铺步长。
            // 对齐单机 ArrangeAllCards：先平铺（角色 + 地区附属），再基于宿主**最终** Position 相对定位。
            var pendingRelative = new System.Collections.Generic.List<(CardUI ui, Control hostUi, bool isSeal, int idx)>();

            foreach (var inst in cards)
            {
                if (inst == null || inst.PlayerTemplate == null) continue;
                bool isSeal = inst.IsSeal;

                // 【2026-10·对齐单机 Arena.Layout:610】宿主判定加 IsSeal 分支：
                // 单机写法 `IsAttached ? AttachedTo : (IsSeal ? SealedBy : null)`；
                // 联机旧写法 `IsAttached ? AttachedTo : SealedBy` 在非结附时会无条件取 SealedBy，
                // 一旦 AttachedTo 解析不到就退化成"地区附属"混入统一平铺行 —— 既挤开横置卡、又不再叠在宿主下。
                CardInstance host = inst.IsAttached ? inst.AttachedTo : (inst.IsSeal ? inst.SealedBy : null);
                if (host != null && host.AreaTemplate == null)
                {
                    // —— 结附/封印于卡（角色或秘社）：挂宿主同容器，相对宿主对齐 ——
                    Control hostUi = null;
                    if (host.CurrentZone == CardZone.CouncilZone)
                    {
                        if (_councilCardUIMap.TryGetValue(host.UID, out var cui) && cui != null) hostUi = cui;
                    }
                    else if (_cardUIMap.TryGetValue(host.UID, out var hui) && hui != null) hostUi = hui;

                    if (hostUi == null || !GodotObject.IsInstanceValid(hostUi)) continue;   // 宿主 UI 未渲染/已释放，跳过
                    // 【2026-10·对齐单机】同容器护栏：附属必须挂到"宿主 UI 所在容器"，
                    // 否则会继承别的容器的坐标系（甚至宿主的横置旋转）而错位（单机 4 处同款护栏）。
                    var hostContainer = hostUi.GetParent() as Control;
                    if (hostContainer == null || !GodotObject.IsInstanceValid(hostContainer)) continue;

                    // 先入树再 Setup（修复：Setup 在 AddChild 前会被 _Ready 覆盖成卡背）
                    CardUI ui;
                    if (previous.TryGetValue(inst, out var old) && ReferenceEquals(old.Instance, inst)
                        && old.GetParent() == hostContainer && _ledger.TryGet(inst.StableId, out var prior)
                        && prior.HostUid == host.UID)
                    {
                        previous.Remove(inst);
                        ui = old;
                        // 延续当前透明度和缩放。CollapseToHostBadge 会按剩余时间重启淡出。
                        // A completed collapse already follows its host through the
                        // ledger. Keep its binding current without reordering siblings.
                        if (!ui.Visible && !ui.IsFlipping && !ui.MoveZApplied)
                        {
                            BindFieldCard(ui, inst, signature, shown, _shownAttachments);
                            _attachSealUis.Add(ui);
                            continue;
                        }
                        _uiFades.RemoveAll(job => job.Node == ui && job.Mode == UiFadeMode.CollapseHide);
                        if (ui.GetIndex() != hostContainer.GetChildCount() - 1)
                            hostContainer.MoveChild(ui, -1);
                    }
                    else
                    {
                        ui = NewBattleCard();
                        hostContainer.AddChild(ui);
                    }
                    BindFieldCard(ui, inst, signature, shown, _shownAttachments);
                    _attachSealUis.Add(ui);   // 【7-1·第二批】本分区自己建的节点，重放时由本分区自清

                    // 相对宿主定位（含宿主对齐、横置旋转、多张下延/上延、ZIndex）
                    // 推迟到 areaGroup 平铺之后统一执行，避免用宿主尚未最终化的 Position 定位。
                    int idx = 0;
                    var hostList = isSeal ? host.SealedCards : host.AttachedCards;
                    if (hostList != null) { int k = hostList.IndexOf(inst); if (k >= 0) idx = k; }
                    pendingRelative.Add((ui, hostUi, isSeal, idx));
                }
                else
                {
                    // —— 附属于地区 / 封印于地区：挂到对应 AreaSlot 争夺区容器，随后统一平铺 ——
                    var slot = _areaSlots.Find(s => s != null && s.AreaUID == inst.ZoneDetailId);
                    var hostContainer = AreaHalf(slot, SeatForAreaHalf(inst));   // 【P1】【B-1】视角归一 + 有效控制者
                    if (hostContainer == null) continue;

                    CardUI ui;
                    if (previous.TryGetValue(inst, out var old) && old.GetParent() == hostContainer &&
                        _directRows.TryGetValue(hostContainer, out var priorRow) && priorRow.Contains(old))
                    {
                        ui = old;
                        previous.Remove(inst);
                    }
                    else
                    {
                        ui = NewBattleCard();
                        hostContainer.AddChild(ui);
                    }
                    if (ui.IsTapped != inst.IsTapped || inst.IsCovert) _dirtyAreaRows.Add(hostContainer);
                    if (BindFieldCard(ui, inst, signature, shown, _shownAttachments)) _dirtyAreaRows.Add(hostContainer);
                    _attachSealUis.Add(ui);
                    if (!areaGroup.TryGetValue(hostContainer, out var list)) areaGroup[hostContainer] = list = new();
                    list.Add(ui);
                }
            }

            // 结附/封印于地区的卡：与容器内角色卡一起均匀平铺（对齐单机 ArrangeAreaAttachmentsAndSeals：
            // 角色 + 地区附属/封印合并成统一序列；结附角色的附属 C 挂在 AttachedZone，绝不在本序列内，
            // 只由下方 pendingRelative 循环相对宿主单独定位）。
            // 【2026-10 修复】角色侧来源改为 RebuildAreaZoneCards 登记的 `_areaRoleGroups`
            // （争夺区 UI **全集**，含形态角色这类 IsAttached==true 的卡），
            // 不再用"遍历 GetChildren() + `!IsAttached && !IsSeal` 过滤"——该过滤会让形态角色
            // 缺席统一平铺 ⇒ 停留旧位并与地区附属完全重叠（两张 JC027 重叠）、其余卡整体位移（横置卡错位）。
            // 合并与平铺走共享实现 CardLayoutHelper.LayoutAreaRow，与单机同源。
            foreach (var old in previous.Values) RetireAttachment(old);
            // A row depends on the ordered roles and direct area attachments.
            // A host's counters or collapsed seals do not change row geometry.
            foreach (var pair in _directRows)
                if (!areaGroup.ContainsKey(pair.Key)) _dirtyAreaRows.Add(pair.Key);
            foreach (var pair in areaGroup)
                if (!_directRows.TryGetValue(pair.Key, out var prior) || !prior.SequenceEqual(pair.Value))
                    _dirtyAreaRows.Add(pair.Key);
            _directRows = areaGroup;
            foreach (var container in areaGroup.Keys)
                if (!_rowSizes.TryGetValue(container, out var lastSize) || lastSize != container.Size)
                    _dirtyAreaRows.Add(container);
            foreach (var container in _areaRoleGroups.Keys)
                if (!_rowSizes.TryGetValue(container, out var size) || size != container.Size)
                    _dirtyAreaRows.Add(container);
            foreach (var container in _dirtyAreaRows)
            {
                if (!IsInstanceValid(container) || container.IsQueuedForDeletion()) continue;
                _areaRoleGroups.TryGetValue(container, out var roles);
                areaGroup.TryGetValue(container, out var attachSeals);
                RowLayoutsForTest++;
                CardLayoutHelper.LayoutAreaRow(container, roles, attachSeals,
                    row => zone.ApplyCovertDisplayOrder(row, c => (c as CardUI)?.Instance));
                // 普通角色的标记已由 SetupCardUI 清理。
                ApplyOnlineRoleMarkers(attachSeals);
                _rowSizes[container] = container.Size;
            }
            _dirtyAreaRows.Clear();

            if (pendingRelative.Count == 0) return;
            var updatedHosts = new HashSet<Control>();
            foreach (var p in OrderHostFirst(pendingRelative))
            {
                LayoutAttachmentRelative(p.ui, p.hostUi, p.isSeal, p.idx);
                if (updatedHosts.Add(p.hostUi)) RefreshHostBadge(p.hostUi);
            }
        }

        /// <summary>给一组争夺区内的卡按实例身份打/清左下角「附属 / 封印」标记（幂等）。</summary>
        private static void ApplyOnlineRoleMarkers(System.Collections.Generic.List<Control> cards)
        {
            if (cards == null) return;
            foreach (var c in cards)
            {
                if (c == null || !GodotObject.IsInstanceValid(c)) continue;
                CardRoleMarker.ApplyFor((c as CardUI)?.Instance, c);
            }
        }

        /// <summary>
        /// 稳定排序：把"宿主本身也是待定位附属"的嵌套附属排在其子级之前（宿主先定位）。
        /// 【2026-10 兜底】附属结附于附属时，若子级先定位会用到父级尚未更新的旧坐标 ⇒ 位置错乱。
        /// 采用"多轮稳定扫描"，无依赖环时保持原相对顺序，有环（异常数据）时按原序兜底输出，绝不丢项。
        /// </summary>
        private static System.Collections.Generic.List<(CardUI ui, Control hostUi, bool isSeal, int idx)> OrderHostFirst(
            System.Collections.Generic.List<(CardUI ui, Control hostUi, bool isSeal, int idx)> items)
        {
            var result = new System.Collections.Generic.List<(CardUI ui, Control hostUi, bool isSeal, int idx)>();
            if (items == null || items.Count == 0) return result;

            var pending = new System.Collections.Generic.List<(CardUI ui, Control hostUi, bool isSeal, int idx)>(items);
            var placed = new System.Collections.Generic.HashSet<CardUI>();
            var pendingHosts = new System.Collections.Generic.HashSet<CardUI>();
            foreach (var p in pending) pendingHosts.Add(p.ui);

            while (pending.Count > 0)
            {
                bool progressed = false;
                for (int i = 0; i < pending.Count;)
                {
                    var p = pending[i];
                    // 宿主不在"待定位集合"中 ⇒ 宿主位置已最终化（争夺区角色/秘社/已定位附属），可以定位
                    bool hostReady = !(p.hostUi is CardUI hc && pendingHosts.Contains(hc) && !placed.Contains(hc));
                    if (!hostReady) { i++; continue; }

                    result.Add(p);
                    placed.Add(p.ui);
                    pending.RemoveAt(i);
                    progressed = true;
                }
                if (!progressed) break;   // 依赖环：按当前顺序兜底，避免死循环
            }

            if (pending.Count > 0) result.AddRange(pending);   // 绝不丢项
            return result;
        }

        /// <summary>
        /// 【P3a·2026-10-18 已实施】cat-2（结附/封印于卡或秘社）改为**宿主卡角标**，与单机
        /// `Arena.CollapseInstanceRelationsToBadges` 同口径：成员卡 UI 一律 `Visible=false`（仍留在原容器，
        /// 供选择窗与 P3b 展开取用），只在宿主右下角显示「附×N / 封×N」。
        /// cat-1（结附/封印于地区）走 `CardLayoutHelper.LayoutAreaRow` 容器平铺，**不受影响**。
        /// 保留本方法名以兼容既有调用点（逐张调用 ⇒ 每次幂等重算宿主角标）。
        /// </summary>
        private void LayoutAttachmentRelative(CardUI ui, Control hostUi, bool seal, int index)
        {
            if (ui != null && GodotObject.IsInstanceValid(ui)) CollapseToHostBadge(ui, hostUi);
        }

        /// <summary>
        /// 【2026-11-04·M3·缺口⑥】cat-2 卡"被折叠成宿主角标"的过渡。
        ///
        /// 原行为是 `ui.Visible = false` 硬切 —— 卡在一帧内消失，玩家读不出"它贴到宿主身上了"。
        /// 现在：若这一份快照里它**上一帧还看得见**（起点表里有它），就从**卡原来的位置**飞向宿主、
        /// 边飞边缩到 0.55 并淡出；否则（本来就是折叠态 / 新卡直接以附属身份登场）直接隐藏。
        ///
        /// **为什么必须区分**：cat-2 的卡每次快照都会重建节点，若不分青红皂白播一遍，
        /// 每份快照都会闪一次 —— 判据只能是"上一帧可见"（`_animPoses` 只收可见节点）。
        ///
        /// 【2026-11-06·B3 取证修正】原实现把节点**摆到宿主中心**再 `FreezeSmoothMove=true`：
        ///  · 位置被改成宿主中心 ⇒ 规划器/实时旧位给的起点全被覆盖；
        ///  · 冻结 ⇒ `CardMoveAnim.CanAnimate` 的 `Frozen` 分支直接返回 false，起点被**静默丢弃**。
        /// 真机取证（`OpponentAttachAnimTests`）：
        /// ```
        /// [B3][进场首帧] 位置=(391,608) 距手牌位=230.0 距宿主位=269.3 冻结=True 目标位=(380,592)
        /// ```
        /// 即卡直接在宿主身上缩掉，位移为零。现在改成"位置留给起点、目标位写宿主角标位，
        /// 不冻结"，由 `CardUI._Process` 从旧位平滑吸附过去。
        /// </summary>
        private void CollapseToHostBadge(CardUI ui, Control hostUi)
        {
            string uid = ui.Instance?.UID;
            string hostUid = HostUidOf(hostUi);
            CardPose fromPose = default;
            bool hasFrom = !string.IsNullOrEmpty(uid)
                           && _animPoses != null
                           && _animPoses.TryGetValue(uid, out fromPose);

            // 【2026-11-06·C1】"上一帧是不是已经贴在同一个宿主身上"——**唯一判据是账本里的宿主**，
            // 不是"起点表里有没有它"。折叠过渡本身是可见的（要边飞边淡出），所以起点表在过渡期间
            // 一定包含它；拿它当判据会让**每一份快照都重播一遍折叠**，而重播的起点是上一帧的中途位置
            // （≈手牌位）。宿主一换地区，那遍折叠就变成"从手牌飞进新地区"——
            // 这正是用户报的「卡a 结附到卡b，卡b 进入地区2，动画却从手牌进入地区」。
            bool alreadyInside = ui.Instance != null && ui.Instance.StableId > 0
                                 && _ledger.TryGet(ui.Instance.StableId, out var prevEntry)
                                 && !string.IsNullOrEmpty(prevEntry.HostUid)
                                 && string.Equals(prevEntry.HostUid, hostUid, StringComparison.Ordinal);

            // 归位目标＝宿主角标位。节点此刻还没被排版（cat-2 不进平铺行，位置留在容器原点）。
            Vector2 badgePos = hostUi != null && GodotObject.IsInstanceValid(hostUi)
                ? LayoutOrigin(hostUi) + (hostUi.Size - ui.Size) * 0.5f
                : ui.GlobalPosition;

            if (alreadyInside)
            {
                // 已经在体内 ⇒ 绝不重播。唯一例外：上一帧正好在折叠中途（节点还看得见、正在变淡），
                // 此时把进度**接上**继续吸附到角标，避免快照把一段动画砍成"半路消失"。
                bool midFade = hasFrom && ui.IsVisibleInTree() && ui.Modulate.A < 0.999f;
                if (!midFade)
                {
                    HideCollapsed(ui);
                    return;
                }

                ui.GlobalPosition = fromPose.Pos;
                ui.TargetPosition = badgePos;
                ui.PinnedTargetPosition = true;
                ui.MouseFilter = Control.MouseFilterEnum.Ignore;
                float alpha = Mathf.Clamp(ui.Modulate.A, 0.02f, 1f);
                StartFade(ui, UiFadeMode.CollapseHide,
                    new Vector2(ui.CollapseScale, ui.CollapseScale), new Vector2(0.55f, 0.55f),
                    UiCollapseHideDuration * alpha, alpha);
                return;
            }

            ui.GlobalPosition = hasFrom ? fromPose.Pos : badgePos;
            ui.TargetPosition = badgePos;
            // `SyncSmoothTargets` 的语义是"当前位置就是静止位"，会把目标改回起点 ⇒ 位移消失。
            ui.PinnedTargetPosition = true;

            if (!hasFrom)
            {
                HideCollapsed(ui);
                return;
            }

            ui.MouseFilter = Control.MouseFilterEnum.Ignore;
            StartFade(ui, UiFadeMode.CollapseHide, Vector2.One, new Vector2(0.55f, 0.55f),
                UiCollapseHideDuration);
        }

        /// <summary>把折叠态卡彻底藏起来，并把折叠专用的缩放/透明度复位（节点每次快照都重建，复位是防呆）。</summary>
        private static void HideCollapsed(CardUI ui)
        {
            if (ui == null || !GodotObject.IsInstanceValid(ui)) return;
            ui.Visible = false;
            ui.ResetCollapseScale();
            ui.Modulate = Colors.White;
        }

        /// <summary>宿主控件的卡 uid（角色/秘社两类宿主）。</summary>
        private static string HostUidOf(Control hostUi)
        {
            return hostUi is CardUI c ? c.Instance?.UID
                 : hostUi is CouncilCardUI cc ? cc.Instance?.UID
                 : null;
        }


        /// <summary>按宿主实例重算「封印区×N / 附属区×N + 右下角指示物」角标（幂等；宿主已释放则忽略）。</summary>
        private static void RefreshHostBadge(Control hostUi)
        {
            if (hostUi == null || !GodotObject.IsInstanceValid(hostUi)) return;
            CardInstance inst = hostUi is CardUI c ? c.Instance : (hostUi as CouncilCardUI)?.Instance;
            if (inst == null) return;
            // 计数口径必须与展开面板的过滤条件**同源**（否则"角标写附属区×2、面板只列 1 张"）：
            // 附属只算 AttachedTo == 本宿主，封印只算 SealedBy == 本宿主（封印于地区的走 cat-1 平铺）。
            // 该口径已收敛进 `CardBadges.ApplyFor`（唯一实现），此处不再重复一份。
            CardBadges.ApplyFor(hostUi, inst);
        }

        // 槽位与分数区共享查询表。跨区时目标节点可能已登记，只能按节点引用删除旧登记。
        private void UnmapAreaCard(AreaCardUI card)
        {
            if (GodotObject.IsInstanceValid(card) && !string.IsNullOrEmpty(card.InstanceUid)
                && _areaCardUIMap.TryGetValue(card.InstanceUid, out var current) && ReferenceEquals(current, card))
                _areaCardUIMap.Remove(card.InstanceUid);
        }

        // 只在当前分数区签名内使用范围，避免每份快照为每张计分卡分配字符串。
        private readonly Dictionary<CardInstance, (int Start, int Length)> _scoreKeys = new();
        private readonly Dictionary<Control, string> _scoreFaces = new();

        private void RebuildScoreZone(string signature)
        {
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return;
            var previous = new Dictionary<Control, string>(_scoreFaces);
            _scoreFaces.Clear();
            for (int p = 1; p <= 2; p++)
            {
                var container = ScoreCtr(p);
                if (container == null) continue;
                var old = GatherCardUIs(container);
                var ordered = new List<Control>(old.Count);
                foreach (var inst in zone.GetZoneCards(CardZone.ScoreZone, p))
                {
                    if (inst == null || !_scoreKeys.TryGetValue(inst, out var range)) continue;
                    var key = signature.AsSpan(range.Start, range.Length);
                    Control node = null;
                    if (inst.AreaTemplate == null && inst.PlayerTemplate != null)
                    {
                        if (!_cardUIMap.TryGetValue(inst.UID, out var ui) || !IsInstanceValid(ui) ||
                            ui.IsQueuedForDeletion() || ui.GetParent() != container || !ReferenceEquals(ui.Instance, inst))
                        {
                            ui = NewBattleCard();
                            container.AddChild(ui);
#if GODOT_WEB
                            ui.AllowMotionSleep = true;
#endif
                            RegisterOnlineCardUI(inst, ui);
                        }
                        if (!previous.TryGetValue(ui, out var shown) || !key.SequenceEqual(shown.AsSpan()))
                        {
                            SetupCardUI(ui, inst, ComputeClientCostMod(inst));
                            ui.SetFace(true);
                            ui.CanDrag = false;
                            ui.SetRestVisualScale(CardZoneScaleAnim.AssetThumbScale);
                        }
                        node = ui;
                    }
                    else if (inst.AreaTemplate != null && _areaCardUIScene != null)
                    {
                        if (!_areaCardUIMap.TryGetValue(inst.UID, out var ui) || !IsInstanceValid(ui) ||
                            ui.IsQueuedForDeletion() || ui.GetParent() != container ||
                            !previous.TryGetValue(ui, out var shown) || !key.SequenceEqual(shown.AsSpan()))
                        {
                            ui = _areaCardUIScene.Instantiate<AreaCardUI>();
                            container.AddChild(ui);
                            ui.Setup(inst.AreaTemplate, inst.UID);
                            ui.SetFace(true);
                            ui.UpdateScoredArea(inst);
                            ui.SetRestVisualScale(CardZoneScaleAnim.AssetThumbScale);
                            ui.MouseFilter = MouseFilterEnum.Pass;
                            _areaCardUIMap[inst.UID] = ui;
                        }
                        node = ui;
                    }
                    if (node == null) continue;
                    _scoreFaces[node] = previous.TryGetValue(node, out var prior) && key.SequenceEqual(prior.AsSpan())
                        ? prior : key.ToString();
                    ordered.Add(node);
                }
                foreach (var node in old)
                {
                    if (_scoreFaces.ContainsKey(node)) continue;
                    if (node is AreaCardUI area) UnmapAreaCard(area);
                    if (node is CardUI card && card.Instance?.UID is string uid &&
                        _cardUIMap.TryGetValue(uid, out var mapped) && mapped == card)
                        _cardUIMap.Remove(uid);
                    container.RemoveChild(node);
                    node.QueueFree();
                }
                if (old.SequenceEqual(ordered)) continue;
                int start = container.GetChildCount() - ordered.Count;
                for (int i = 0; i < ordered.Count; i++)
                    if (ordered[i].GetIndex() != start + i) container.MoveChild(ordered[i], start + i);
                CardLayoutHelper.LayoutStacked(container, ordered);
            }
        }

        private System.Collections.Generic.List<Control> GatherCardUIs(Control container)
        {
            var list = new System.Collections.Generic.List<Control>();
            if (container == null) return list;
            foreach (Node child in container.GetChildren())
                if ((child is CardUI || child is AreaCardUI) && GodotObject.IsInstanceValid(child))
                    list.Add((Control)child);
            return list;
        }

        /// <summary>
        /// 【2026-11-07·S7】堆叠条目的身份签名：**相邻两份快照之间必须稳定**，内容一改就变。
        ///
        /// 只取身份字段（控制者 / 类别 / 来源 / 卡文），**不含 `Targets`**：
        /// 目标变化只需重新绑定箭头。重复签名按旧显示顺序逐个消耗。
        /// </summary>
        private readonly record struct StackRowKey(int Owner, int Controller, bool Card, ResolveKind Kind,
            string Source, string Area, string Effect, string CardText, bool FaceDown);

        private static StackRowKey StackEntrySignature(StackEntry e) =>
            new(e.OwnerId, e.ControllerId, e.IsCard, e.Kind, e.SourceCardUid ?? "",
                e.WonAreaUid ?? "", e.EffectText ?? "", e.EffectCardText ?? "", e.FaceDown);

        private void RemoveStackRow(StackEntryUI old)
        {
            if (_focusRow == old) _focusRow = null;
            _stackEntryUIMap.Remove(old);
            if (_stackArrows.Remove(old, out var arrows))
                foreach (var arrow in arrows) RetireStackArrow(arrow);
            RetireStackEntry(old);
        }

        // 常见的栈顶追加/弹出只扫描相同前缀，不查询场景树，不移动保留节点。
        // 中间插入或重排时，只有发生分歧的后缀需要建立按签名分组的队列。
        private int MatchStackRows(IReadOnlyList<StackEntry> entries, StackEntry resolving)
        {
            int count = entries.Count + (resolving == null ? 0 : 1);
            StackEntry RowAt(int i) => i < entries.Count ? entries[i] : resolving;
            int prefix = 0;
            while (prefix < count && prefix < _stackRows.Count &&
                   StackEntrySignature(_stackRows[prefix].Entry) == StackEntrySignature(RowAt(prefix)))
                prefix++;

            Dictionary<StackRowKey, Queue<StackEntryUI>> remaining = null;
            if (prefix < count && prefix < _stackRows.Count) remaining = new();
            for (int i = prefix; i < _stackRows.Count; i++)
            {
                var old = _stackRows[i];
                if (remaining == null) { RemoveStackRow(old); continue; }
                var key = StackEntrySignature(old.Entry);
                if (!remaining.TryGetValue(key, out var matches)) remaining[key] = matches = new();
                matches.Enqueue(old);
            }
            _stackRows.RemoveRange(prefix, _stackRows.Count - prefix);
            for (int i = prefix; i < count; i++)
            {
                StackEntryUI row = null;
                if (remaining != null && remaining.TryGetValue(StackEntrySignature(RowAt(i)), out var matches))
                    matches.TryDequeue(out row);
                _stackRows.Add(row);
            }
            if (remaining != null)
                foreach (var matches in remaining.Values)
                    foreach (var old in matches) RemoveStackRow(old);
            return prefix;
        }

        private void RefreshStackUI()
        {
#if !UWPRO_WEB_RELEASE
            using var timing = new StackTiming("radio.refresh");
#endif
            if (_stackContainer == null) return;

            var stack = _matchClient?.ClientStackManager;
            var entries = stack?.Entries ?? Array.Empty<StackEntry>();
            var resolving = stack?.Resolving;
            var snaps = _matchClient?.ClientStackSnapshot;
            int followIndex = FindNewestStackAddition(_lastStackForScroll, snaps);
            int previousCount = _lastStackForScroll?.Count ?? 0;
            int rowCount = entries.Count + (resolving != null ? 1 : 0);
            if (rowCount == 0) FinishStackFollow();
            else if (followIndex < 0 && (previousCount > rowCount ||
                (resolving != null && _lastStackForScroll?.Any(e => e?.Resolving == true) != true)))
                followIndex = rowCount - 1;
            _lastStackForScroll = snaps;
            if (_stackEntryScene == null) return;
            int prefix = MatchStackRows(entries, resolving);
            bool hasTargets = false;
            for (int i = 0; i < _stackRows.Count; i++)
            {
                var entry = i < entries.Count ? entries[i] : resolving;
                hasTargets |= entry.Targets is { Count: > 0 };
                var snap = (snaps != null && i < snaps.Count) ? snaps[i] : null;
                var ui = _stackRows[i];
                if (ui != null)
                {
                    ui.UpdateProjectedEntry(entry);
                    ui.SetProtection(snap);
                    if (i >= prefix && ui.GetIndex() != i) _stackContainer.MoveChild(ui, i);
                    _stackEntryUIMap[ui] = entry;
                    if (i == followIndex) FollowStackEntry(ui);
                    continue;
                }

#if GODOT_WEB
                if (_stackReserve?.GetChildCount() > 0)
                {
                    ui = _stackReserve.GetChild<StackEntryUI>(-1);
                    _stackReserve.RemoveChild(ui);
                }
                else
#endif
                    ui = _stackEntryScene.Instantiate<StackEntryUI>();
                _stackRows[i] = ui;
                ui.FocusSource = FocusSource;
                _stackContainer.AddChild(ui);
                if (ui.GetIndex() != i) _stackContainer.MoveChild(ui, i);
                // Resolve once. A snapshot path takes precedence over local fallback
                // art, so a late local texture cannot overwrite the projected one.
                string artPath = !entry.IsCard && !entry.FaceDown && snap is { FaceDown: false }
                    ? ResolveSnapshotSourceArtPath(snap) : null;
                bool areaArt = snap?.SourceIsArea == true && !string.IsNullOrEmpty(artPath);
                ui.SetupProjected(entry, null, areaArt ? string.Empty : artPath);
                ui.SetProtection(snap);
                if (entry.IsCard && entry.SourceCard != null && _stackInFlights.Contains(entry.SourceCard.StableId))
                    ui.ShownCard?.Hide();
                StartFadeIn(ui);

                // 效果型：客户端没有 StackEffect 实例，用快照下发的来源卡信息补来源卡图
                // 【2026-11-30·秘密计划堆叠脱敏】对手视角的隐藏条目一律不补来源卡图（快照里已清空，
                // 这里显式跳过，避免将来有人把 `SourceArtPath` 回填成别的字段时把牌面漏回去）。
                if (areaArt) ui.AttachAreaCardByPath(artPath, _areaCardUIScene);
                if (entry.Kind == ResolveKind.AreaWon && !string.IsNullOrEmpty(entry.WonAreaUid)
                    && snap?.SourceIsArea != true)
                {
                    var slot = _areaSlots.Find(s => s != null && s.AreaUID == entry.WonAreaUid);
                    if (slot?.Data != null) ui.AttachAreaCard(slot.Data, _areaCardUIScene);
                }

                _stackEntryUIMap[ui] = entry;
                if (i == followIndex) FollowStackEntry(ui);
            }

            RefreshStackLights();
            if (hasTargets || _stackArrows.Count != 0) RedrawStackArrows();
        }

        /// <summary>
        /// 【2026-10-20】由堆叠快照取"来源卡图路径"。
        ///
        /// 优先级：① 服务端下发的 `SourceArtPath`（精确路径，秘社卡唯一可靠来源）；
        ///         ② 老服务端不传时的回退——按"来源是否秘社"分别按约定拼。
        /// 背景：秘社卡图实际归档在 `CouncilCards/JC/`，而 UID 前缀是 `MSJC`，
        /// 早期实现按 UID 前缀拼成了 `CouncilCards/MSJC/...` ⇒ 实测
        /// `Resource file not found: res://Cards/Image/CouncilCards/MSJC/MSJC016_songwangzhe.jpg`，
        /// 表现为"秘社效果进堆叠看不到卡图"。
        /// </summary>
        private static string ResolveSnapshotSourceArtPath(Script.Net.StackEntrySnap snap)
        {
            if (snap == null) return null;
            if (!string.IsNullOrEmpty(snap.SourceArtPath)) return snap.SourceArtPath;   // ① 精确路径
            if (string.IsNullOrEmpty(snap.SourceTemplateUid)) return null;             // ② 无来源信息
            // 【2026-11-11】老服务端不下发 `SourceArtPath` 时，地区条目**不能**再按玩家卡前缀拼：
            // `SourceTemplateUid` 是 DQxxx，旧回退会算出 `PlayerCards/DQ/...webp` 这种不存在的路径
            // ⇒ ResourceLoader 报错、堆叠区空白。地区卡图文件名恒＝模板 UID（全 29 张实测）。
            if (snap.SourceIsArea) return CardArtPath.ForAreaUid(snap.SourceTemplateUid);
            return snap.SourceIsCouncil
                ? ResolveCouncilCardImagePath(snap.SourceTemplateUid)
                : ResolvePlayerCardImagePath(snap.SourceTemplateUid);
        }

        /// <summary>
        /// 按条目 Targets 创建箭头实例。
        /// 【2026-11-03·用户口径】颜色＝**打出/发动并做出选择的那一方**：座位1 红、座位2 蓝，
        /// 取不到归属时灰色（不再默认成蓝色）。唯一判定见 <see cref="StackArrowColor"/>；
        /// 服务端侧"选择者"由 `TurnManager.TriggerChooserSeat` 写进 `StackEntry.ControllerId`。
        /// </summary>
        private void RedrawStackArrows()
        {
#if !UWPRO_WEB_RELEASE
            using var timing = new StackTiming("radio.arrows");
#endif
            if (_arrowLayer == null || _stackArrowScene == null) return;
            foreach (var row in _stackRows)
            {
                var entry = row.Entry;
                int count = entry.Targets?.Count ?? 0;
                if (!_stackArrows.TryGetValue(row, out var arrows))
                {
                    if (count == 0) continue;
                    _stackArrows[row] = arrows = new(count);
                }
                while (arrows.Count > count)
                {
                    RetireStackArrow(arrows[^1]);
                    arrows.RemoveAt(arrows.Count - 1);
                }
                if (count == 0) { _stackArrows.Remove(row); continue; }
                for (int i = 0; i < count; i++)
                {
                    if (i == arrows.Count)
                    {
                        var arrow = _stackArrowScene.Instantiate<StackArrow>();
                        arrow.ZIndex = Layers.Arrows;
                        arrow.ZAsRelative = false;
                        arrow.Hide();
                        _arrowLayer.AddChild(arrow);
                        arrows.Add(arrow);
                    }
                    var t = entry.Targets[i];
                    arrows[i].SetColor(StackArrowColor.ColorOf(entry, t));
                    arrows[i].SetBendSeat(StackArrowColor.SeatOf(entry, t));
                }
            }
            // _Process 在快照泵之后统一计算端点，避免同帧重复扫描。
        }

        private static void RetireStackArrow(StackArrow arrow)
        {
            if (!GodotObject.IsInstanceValid(arrow)) return;
            arrow.Hide();
            arrow.QueueFree();
        }

        private readonly record struct ArrowTargetKey(StackTargetRef.RefKind Kind, string Card,
            string Area, int Slot, int Player);

        private void UpdateStackArrowEndpoints()
        {
#if !UWPRO_WEB_RELEASE
            using var timing = new StackTiming("radio.endpoints");
#endif
            if (_arrowLayer == null || _stackArrows.Count == 0) return;
            // 同帧内多条箭头可指向同一目标。下一帧重新测量，跟随滚动、裁剪和飞行。
            _stackTargetCenters.Clear();
            // ArrowLayer 在 ScrollContainer 外，Godot 不会替它裁掉已滚出视口的来源。
            // 保留条目和箭头绑定，每帧按实际裁剪范围恢复滚回来的条目。
            var viewport = _stackScroll?.GetGlobalRect() ?? default;
            bool clip = _stackScroll?.ClipContents == true && viewport.HasArea();
            bool hidden = _stackScroll != null && !_stackScroll.IsVisibleInTree();
            foreach (var (row, arrows) in _stackArrows)
            {
                var bounds = row.GetGlobalRect();
                if (hidden || (clip && !viewport.Intersects(bounds)))
                {
                    foreach (var offscreen in arrows)
                        if (offscreen.Visible) offscreen.Hide();
                    continue;
                }
                var targets = row.Entry.Targets;
                var from = row.GetGlobalCenter();
                _stackTargetScratch.Clear();
                for (int i = 0; i < arrows.Count; i++)
                {
                    var target = targets != null && i < targets.Count ? targets[i] : null;
                    Vector2? center = null;
                    if (target != null)
                    {
                        var key = new ArrowTargetKey(target.Kind, target.CardUid, target.AreaUid,
                            target.AreaSlotId, target.PlayerId);
                        if (!_stackTargetCenters.TryGetValue(key, out center))
                            _stackTargetCenters[key] = center = ResolveStackTargetCenter(target);
                    }
                    var arrow = arrows[i];
                    if (center == null)
                    {
                        if (arrow.Visible) arrow.Hide();
                        continue;
                    }
                    var point = center.Value;
                    int duplicates = 0;
                    if (arrows.Count > 1)
                    {
                        foreach (var prior in _stackTargetScratch)
                            if (prior.DistanceSquaredTo(point) < 1f) duplicates++;
                        _stackTargetScratch.Add(point);
                    }
                    var direction = point - from;
                    if (duplicates > 0 && direction.LengthSquared() > 0.0001f)
                    {
                        direction = direction.Normalized();
                        point += new Vector2(-direction.Y, direction.X) * (12f * duplicates);
                    }
                    if (!arrow.Visible) arrow.Show();
                    arrow.SetPoints(from, point);
                }
            }
        }

        private Vector2? ResolveStackTargetCenter(StackTargetRef target)
        {
            if (target == null) return null;
            switch (target.Kind)
            {
                case StackTargetRef.RefKind.Card:
                    // 【2026-11-05·DQ029】必须查**全部三张卡表**：秘社卡走 `_councilCardUIMap`、
                    // 墓地卡走 `_graveyardCardUIMap`，都不在 `_cardUIMap` 里。
                    // 只查 `_cardUIMap` ⇒ 结附秘社/墓地卡的目标解析为 null ⇒ 该支箭头被静默丢弃
                    // （用户实测：DQ029「附属结附于秘社」一条箭头都不画）。
                    if (TryGetAnyCardUiRect(target.CardUid, out var cardRect))
                        return cardRect.GetCenter();
                    return null;
                case StackTargetRef.RefKind.Area:
                    AreaSlot slot = null;
                    if (!string.IsNullOrEmpty(target.AreaUid))
                        slot = _areaSlots.Find(s => s != null && s.AreaUID == target.AreaUid);
                    if (slot == null && target.AreaSlotId >= 1 && target.AreaSlotId <= _areaSlots.Count)
                        slot = _areaSlots[target.AreaSlotId - 1];
                    if (slot == null || !GodotObject.IsInstanceValid(slot)) return null;
                    var visibleArea = ClipAreaChildRect(slot, slot.GetGlobalRect());
                    return visibleArea.HasArea() ? visibleArea.GetCenter() : null;
                case StackTargetRef.RefKind.Player:
                    // 【P1】视角归一：玩家目标箭头指向"该座位在界面上实际所在的那一侧"
                    var pArea = PlayerAreaNode(target.PlayerId);
                    if (pArea != null) return pArea.GlobalPosition + pArea.GetRect().Size / 2f;
                    return null;
                case StackTargetRef.RefKind.Hand:
                    // 【2026-11-05·DQ029】"从手中放置"：此刻牌还在手牌里（对对手不可见），
                    // 指具体某张卡既指不准也泄露信息 ⇒ 只指出牌的那片**手牌区**（视角归一，本方手牌恒在下方）。
                    var hand = HandCtr(target.PlayerId);
                    if (hand != null && GodotObject.IsInstanceValid(hand))
                    {
                        var hs = hand.GetRect().Size;
                        if (hs.X > 1f && hs.Y > 1f) return hand.GlobalPosition + hs / 2f;
                        // 容器尺寸退化（尚未排版/空手牌）⇒ 退到该座位玩家区中心，别让箭头整支消失
                    }
                    var pAreaHand = PlayerAreaNode(target.PlayerId);
                    if (pAreaHand != null) return pAreaHand.GlobalPosition + pAreaHand.GetRect().Size / 2f;
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>
        /// 按 UID 取「卡面 UI 的真实视觉矩形」，**覆盖全部卡表**。
        ///
        /// 🔴 为什么不只查 `_cardUIMap`：三张表各有独立归属，不能为了省事合并
        /// （秘社 UI 是 `CouncilCardUI`、墓地是缩略堆，塞进 `_cardUIMap` 会破坏
        /// `SyncSmoothTargets` / `FindCardUiByUid` 的语义，见字段注释）。
        /// 但"按 UID 找它在屏幕上的位置"这件事必须三张表都看——否则指向秘社卡
        /// 或墓地卡的目标（堆叠箭头、将来的其它指向性 UI）会解析不到而被静默丢弃。
        /// 顺序：场上卡 → 秘社 → 墓地（同 UID 理论上不会跨表重复）。
        /// </summary>
        private bool TryGetAnyCardUiRect(string uid, out Rect2 rect)
        {
            rect = new Rect2();
            if (string.IsNullOrEmpty(uid)) return false;

            if (_cardUIMap.TryGetValue(uid, out var fieldUi)
                && fieldUi != null && GodotObject.IsInstanceValid(fieldUi))
            {
                rect = ClipAreaChildRect(fieldUi, fieldUi.GetVisualGlobalRect());
                return rect.HasArea();
            }
            if (_councilCardUIMap.TryGetValue(uid, out var councilUi)
                && councilUi != null && GodotObject.IsInstanceValid(councilUi))
            {
                rect = CardLayoutHelper.VisualGlobalRect(councilUi);
                return true;
            }
            if (_graveyardCardUIMap.TryGetValue(uid, out var graveUi)
                && graveUi != null && GodotObject.IsInstanceValid(graveUi))
            {
                rect = graveUi.GetVisualGlobalRect();
                return true;
            }
            if (_areaCardUIMap.TryGetValue(uid, out var areaUi) && GodotObject.IsInstanceValid(areaUi))
            {
                rect = ClipAreaChildRect(areaUi, areaUi.GetVisualGlobalRect());
                return rect.HasArea();
            }
            return false;
        }

        /// <summary>【测试观测口】堆叠目标落点解析（null＝无法定位 ⇒ 该支箭头会被丢弃）。</summary>
        internal Vector2? ResolveStackTargetCenterForTest(StackTargetRef target)
            => ResolveStackTargetCenter(target);

        /// <summary>【测试观测口】按 UID 找卡面矩形（覆盖场上卡 / 秘社 / 墓地三张表）。</summary>
        internal bool TryGetAnyCardUiRectForTest(string uid, out Rect2 rect)
            => TryGetAnyCardUiRect(uid, out rect);

        private readonly CounterMotion _counterMotion = DisplayServer.GetName() == "headless" ? null : new();

        private void SyncCounterMotion(GameSnapshot snap)
        {
            if (_counterMotion == null) return;
            _counterMotion.Begin(snap.PublicHistoryMatchId, _viewSeat);
            foreach (var (uid, card) in _cardUIMap)
                if (IsInstanceValid(card) && card.Instance is { } inst && card.IsFaceUp &&
                    CounterMotion.OnField(inst.CurrentZone, card.StackedMode))
                    _counterMotion.Card(uid, card);
            foreach (var (uid, council) in _councilCardUIMap)
                if (IsInstanceValid(council) && council.IsFaceUp) _counterMotion.Card(uid, council);
            foreach (var slot in _areaSlots)
                if (IsInstanceValid(slot) && slot.GetAreaCardUI() is { IsFaceUp: true } area)
                    _counterMotion.Area(slot.AreaUID, area);
            for (int seat = 1; seat <= 2; seat++)
                if (CouncilCtr(seat)?.GetNodeOrNull<Control>("CoreArea/CoreAreaCard") is { } core)
                    _counterMotion.Core(seat == 1 ? "core:1" : "core:2", core);
            _counterMotion.End();
        }

        /// <summary>刷新各地区势力标记（从客户端投影 AreaManager 读取）。</summary>
        private void RefreshAreaMarks()
        {
            var areaMgr = _matchClient?.ClientAreaManager;
            if (areaMgr == null) return;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                var m = areaMgr.GetMarks(slot.AreaUID);
                slot.UpdateMarks(m.p1, m.p2);
                // 【毁灭·2026-11-22】"有毁灭标记的地区＝被毁灭的地区"必须在盘面上读得到
                //（用户口径：地区居中显示文字，有势力标记时显示在其下方）。
                // 判据只用 `IsAreaDestroyed`（读地区卡实例的 `Counters["毁灭标志"]`），不在这里数标志。
                slot.UpdateDestroyMark(areaMgr.IsAreaDestroyed(slot.AreaUID));
                // 【JZ-RF03·2026-11-23】地区上的**时间标志**同样要读得到（JZ036 血祭自己放、
                // JZ036 后半段还要按"四个或更多时间标志"毁灭地区）。快照早就下行并还原进地区卡实例了，
                // 缺的只是这一层 UI 投影：此前只投"毁灭布尔"，放完标志盘面一片空白。
                slot.UpdateTimeMark(areaMgr.GetAreaCounter(slot.AreaUID, AreaManager.TimeMarkName));
            }
        }

        // ==================== 剩余交互：投降 / 现身 / 激活（意图上行） ====================

        /// <summary>本地玩家投降。仅允许操作自己，越权忽略。</summary>
        public void DoConcede(int playerId)
        {
            if (_matchClient == null || !IsLocalPlayer(playerId)) return;
            SendIntentWithSeat(playerId, PlayerIntent.Kind.Concede);
            GD.Print($"[ArenaOl] 上行 Concede: 玩家{playerId}");
        }

        // ==================== PM 调试命令（联机服务端权威执行） ====================
        /// <summary>
        /// Shift+Enter 执行输入框内的 PM 命令（逐行上行 DebugCommand 意图，服务端权威执行）。
        /// 另：`~` / `` ` `` 键**先于**字符插入被拦截 —— 关闭命令框并吞掉该次按键（命令框不接受 `~` 字符）。
        /// </summary>
        private void OnCommandInputGuiInput(InputEvent @event)
        {
            if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;

            // 反引号/波浪线键：不插入字符，直接关闭命令框（与 _Input 的开关行为一致）
            if (IsCommandToggleKey(key))
            {
                ToggleCommandInput();
                _commandInput?.AcceptEvent();
                return;
            }

            if (key.Keycode != Key.Enter && key.Keycode != Key.KpEnter) return;
            if (!key.ShiftPressed) return;   // 无 Shift 交给 TextEdit 换行
            if (_commandInput == null) return;
            string text = _commandInput.Text;
            if (SendPMBatch(text)) _commandInput.Text = "";
            else if (PmAuthorizationMissing) ShowNoticeWindow(PmPermissionHint);
            _commandInput?.AcceptEvent();
        }

        /// <summary>把多行 PM 命令逐行作为 DebugCommand 意图上行（空行/# 注释跳过）。</summary>
        private bool SendPMBatch(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || _matchClient == null || PmAuthorizationMissing) return false;
            foreach (var raw in text.Split(new[] { '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.DebugCommand, line);
                GD.Print($"[ArenaOl] 上行 DebugCommand: {line}");
            }
            return true;
        }

        private const string PmPermissionHint = "请先申请撤销，双方同意后才能使用 PM 命令。";
        private bool PmAuthorizationMissing => _matchClient?.LastSnapshot?.UndoEnabled != true;

        // Web 触屏模拟的左键可能没有 DoubleClick。只补标原事件，让拖拽、地区和 GUI 共用一次判定。
        internal sealed class TouchDoubleTap
        {
            private const ulong WindowMs = 420;
            private const float Slop = 24; // 战场视口坐标
            private string _target;
            private Vector2 _start;
            private ulong _time;
            private bool _released;

            internal void Update(InputEvent ev, ulong now, string target = null)
            {
                if (ev is InputEventMouseMotion motion)
                {
                    if (_target != null && !_released && motion.GlobalPosition.DistanceTo(_start) > Slop)
                        _target = null;
                    return;
                }
                if (ev is not InputEventMouseButton mb || mb.ButtonIndex != MouseButton.Left) return;
                if (mb.Device != InputEvent.DeviceIdEmulation || mb.Canceled || mb.DoubleClick)
                {
                    _target = null;
                    return;
                }
                if (!mb.Pressed)
                {
                    _released = mb.GlobalPosition.DistanceTo(_start) <= Slop;
                    return;
                }
                if (_released && target != null && target == _target && now - _time <= WindowMs
                    && mb.GlobalPosition.DistanceTo(_start) <= Slop)
                {
                    mb.DoubleClick = true;
                    _target = null;
                    return;
                }
                _target = target;
                _start = mb.GlobalPosition;
                _time = now;
                _released = false;
            }
        }

        private readonly TouchDoubleTap _touchDoubleTap = new();

        /// <summary>反引号 ` 切换 PM 命令输入框可见性（与单机 Arena 的按键一致，Key 96）。</summary>
        public override void _Input(InputEvent @event)
        {
            if (_matchSettings?.Visible == true || _passPrompt != null) return;
            if (!PhaseInputLocked && @event is InputEventMouseButton { Pressed: true } toolPress && _settingsButton is { Disabled: false }
                && _settingsButton.GetGlobalRect().HasPoint(toolPress.GlobalPosition)) return;
            if (@event is InputEventMouse)
            {
                string target = null;
                if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } touch
                    && touch.Device == InputEvent.DeviceIdEmulation && !PhaseInputLocked
                    && !_activationTargetActive && !_activationSelectionBusy && !_noticeWindowOpen
                    && _badgePeek?.ContainsGlobalPoint(touch.GlobalPosition) != true)
                    target = PickPmDirectUidAt(touch.GlobalPosition) ?? PickPmAreaAt(touch.GlobalPosition)?.AreaUID;
                _touchDoubleTap.Update(@event, Time.GetTicksMsec(), target);
            }
            if (ConsumeHandGesture(@event)) { GetViewport().SetInputAsHandled(); return; }
            if (@event is InputEventMouse buttonEvent && PreviewActionHit(buttonEvent.GlobalPosition)) return;
            CancelStackFollowOnScrollInput(@event);
            if (PanAreas(@event)) { AcceptEvent(); return; }
            if (PhaseInputLocked)
            {
                if (!AllowsPhasePassInput(@event)) GetViewport().SetInputAsHandled();
                return;
            }
            if (GodotObject.IsInstanceValid(_historyDragSource) && _historyDragSource.IsDragging
                && _historyDragSource.UsesHandTargetArrow)
            {
                if (@event is InputEventMouseMotion motion)
                {
                    _handTargetPointer = motion.GlobalPosition;
                    UpdateHandTargetArrow();
                }
                if (@event is InputEventMouseButton release && release.ButtonIndex == MouseButton.Left && !release.Pressed)
                {
                    _historyDragSource.EndDrag(release.GlobalPosition);
                    // 仍把松手交给 GUI，以便释放按下时捕获的控件。
                    return;
                }
            }
            if (@event is InputEventMouseButton scrollPointer && _areaScroll?.Visible == true
                && _areaScroll.GetGlobalRect().HasPoint(scrollPointer.GlobalPosition)) return;

            if (_historyDrawer != null)
            {
                _historyDrawer.SetYielding(HistoryMustYield());
                if (@event is InputEventMouseButton pointer && pointer.Pressed
                    && _historyDrawer.CapturesPointer(pointer.GlobalPosition)) return;
                if (@event is InputEventKey historyKey && _historyDrawer.HasHistoryFocus())
                {
                    if (historyKey.Pressed && !historyKey.Echo && historyKey.Keycode == Key.Escape)
                    {
                        _historyDrawer.CloseFromKeyboard();
                        AcceptEvent();
                    }
                    if (historyKey.Keycode is Key.Space or Key.Enter or Key.KpEnter or Key.Escape)
                        return;
                }
            }
            // 【双 Bot 观战】两个座位都由 Bot 驾驶时，**空格让过必须吞掉**：
            // 空格是"以当前行动权玩家身份让过"，会把 Bot 刚要打的那一手让掉（观战看到的就不再是
            // Bot 的真实行为）。视角切换（F1/F2）、Esc、反引号命令框一律放行。
            if (LocalMatchLauncher.Instance?.BothSeatsAreBots == true
                && @event is InputEventKey botKey && botKey.Pressed && !botKey.Echo
                && botKey.Keycode == Key.Space)
                return;

            // 【2026-12-04·用户报障】空格让过必须**先于 GUI** 处理。
            // 原因：Godot 的 `BaseButton` 在持有焦点时会把 `ui_accept`（默认含 Space/Enter）当成
            // "按我"并 `accept_event()` 吞掉 ⇒ 走 `_UnhandledKeyInput` 的 `case Key.Space` 根本收不到。
            // 表现就是"点过「建立资产」按钮后按空格不让过，反而又弹一次蒙版提示"。
            // 这里放在 GUI 之前：按钮已经全部 `MakeMouseOnly`（不可聚焦），这条同时是第二道保险。
            if (@event is InputEventKey spaceKey && spaceKey.Pressed && !spaceKey.Echo
                && spaceKey.Keycode == Key.Space)
            {
                var spaceFocus = GetViewport()?.GuiGetFocusOwner();
                if (spaceFocus is LineEdit || spaceFocus is TextEdit) return;   // 正在输入：空格归文本框
                if (spaceFocus is BaseButton spaceBtn && GodotObject.IsInstanceValid(spaceBtn))
                    spaceBtn.ReleaseFocus();                                    // 历史遗留的焦点：先摘掉再说
                PassAsPriority();
                AcceptEvent();
                return;
            }

            // 【2026-11-20·用户口径】悬浮卡面 UI 支持滚轮放大/缩小（全进程统一比例，上限 2/3 屏高）。
            // 必须放在 `_Input`（先于 GUI）：浮层自身 `MouseFilter=Ignore` 收不到滚轮，而 GUI 命中到
            // 卡牌（`MouseFilter=Stop`）时会把滚轮标成已处理 ⇒ `_UnhandledInput` 那条路根本到不了。
            // 【2026-11-22·用户口径】`TryHandleWheel` 内已加"同卡静止 ≥ 2s"的门槛：指针只是路过时
            // 滚轮不被吃掉，仍归鼠标下面的列表/面板（默认用途）。
            // 两个让位：① 落点在 PM 面板可见区 → 让给面板滚指令列表；② 落点在角标/堆叠浮窗里 →
            // 让给浮窗自己的横向滚动条（那里滚轮有本来的用途）。
            if (@event is InputEventMouseButton zoomMb && zoomMb.Pressed
                && (zoomMb.ButtonIndex == MouseButton.WheelUp || zoomMb.ButtonIndex == MouseButton.WheelDown)
                && !PmPadCoversPoint(zoomMb.GlobalPosition)
                && !(_badgePeek != null && GodotObject.IsInstanceValid(_badgePeek) && _badgePeek.Visible
                     && _badgePeek.ContainsGlobalPoint(zoomMb.GlobalPosition))
                && CardHoverPreview.TryHandleWheel(zoomMb.ButtonIndex, GetViewportRect().Size.Y))
            {
                AcceptEvent();
                return;
            }

            // 【2026-10-27 修复·PM 框抢焦点】命令框开着且焦点在它身上时，点击框外要把焦点摘掉，
            // 否则空格 / F1 / F2 会一直被 `_UnhandledKeyInput` 的"正在输入"守卫放掉。
            // 放在最前面：不吞事件，只摘焦点（该次点击照常落到卡牌/按钮上）。
            if (@event is InputEventMouseButton focusMb && focusMb.Pressed
                && focusMb.ButtonIndex == MouseButton.Left)
                ReleaseCommandInputFocusOnClickOutside(focusMb.GlobalPosition);

            // 【PmPad·P1 拾取态】**必须排在这里**（紧跟"摘焦点"、早于所有卡牌/地区交互分支）：
            //  · 点在面板可见区域内 → 直接 return（交给 GUI，否则面板按钮点不动）；
            //  · 命中有则回填槽位，未命中只提示（不退出武装）；
            //  · 无论命中与否都吞事件 —— 否则同一击会继续落到"双击激活 / 起拖 / 选目标"上。
            if (_pmArmedKey != null && @event is InputEventMouseButton pmMb && pmMb.Pressed)
            {
                if (_pmPad != null && GodotObject.IsInstanceValid(_pmPad)
                    && _pmPad.ContainsGlobalPoint(pmMb.GlobalPosition))
                    return;
                if (pmMb.ButtonIndex == MouseButton.Right) { DisarmPmPick(); AcceptEvent(); return; }
                if (pmMb.ButtonIndex == MouseButton.Left) { HandlePmPick(pmMb.GlobalPosition); AcceptEvent(); return; }
            }
            if (_pmArmedKey != null && @event is InputEventKey pmKey && pmKey.Pressed && !pmKey.Echo
                && pmKey.Keycode == Key.Escape)
            {
                DisarmPmPick();
                AcceptEvent();
                return;
            }

            if (_fieldTimeMarkers != null && @event is InputEventMouseButton { Pressed: true } markerClick
                && markerClick.ButtonIndex is MouseButton.Left or MouseButton.Right)
            {
                string uid = PickLegalActivationTargetAt(markerClick.GlobalPosition);
                if (uid != null)
                {
                    ChangeFieldTimeMarkers(uid, markerClick.ButtonIndex == MouseButton.Left ? 1 : -1);
                    AcceptEvent();
                }
                return;
            }

            // 指示物翻页交给卡面 GUI，避免同时发动能力或起拖。
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } tap &&
                _activateDragSource == null && BattleCounters.HitOverflow(GetViewport().GuiGetHoveredControl(), tap.GlobalPosition))
                return;

            // 【2026-10-19 修复·JC020（与单机 Arena._Input 同款）】展开面板盖在场上卡之上，而本方法
            // 先于 Control `_GuiInput` 执行：落点命中"可发动卡/选目标区域"时会 `AcceptEvent()` 吞掉左键
            // ⇒ 面板里的卡收不到单击/双击。落点在可见面板内时一律放行给 GUI。
            // 只放行"按下"，且激活拖拽中不介入（否则在面板上方松手会漏掉 EndOnlineActivateDrag）。
            if (@event is InputEventMouseButton peekMb && peekMb.Pressed
                && peekMb.ButtonIndex == MouseButton.Left && _activateDragSource == null
                && _badgePeek != null && GodotObject.IsInstanceValid(_badgePeek) && _badgePeek.Visible
                && _badgePeek.ContainsGlobalPoint(peekMb.GlobalPosition))
                return;

            // 【2026-11-11·PM 面板点击穿透】面板展开、落点在其可见矩形内 ⇒ 直接放行给 GUI。
            //
            // `_Input` 是 Node 级全局回调，**先于** Control._GuiInput 且绕过 GUI 命中链；下面
            // `PickFieldCardAt` / `PickLegalActivationAreaAt` / 双击地区等分支都是纯几何命中并
            // `AcceptEvent()` 吞掉事件 ⇒ `_body` 的 MouseFilter=Stop 只在 GUI 阶段生效，挡不住它们。
            // 这是**输入路由**问题而非层级问题：PmPad(910，绝对层) 本就压在卡牌带 300~399 之上，
            // 「卡浮到面板上面」只是底色 alpha 0.78 半透明 + 命中后抬层的观感，**不要去调 ZIndex**。
            // P2 视角更明显：右侧停靠带下压着 P2 资产区 / 行动按钮 / 最右地区槽，`ViewCtr` 换的是
            // 座位↔容器映射（上下与归属，x 区间两视角相同）⇒ 该区域在 P2 恰是操作者正在点的可见卡。
            // 口径：**不限 ButtonIndex**（滚轮要进 GUI 滚指令/历史列表，右键不该再触发手牌多选）；
            // 只拦「按下」且激活拖拽中不介入（否则漏 EndOnlineActivateDrag）；绝不能 AcceptEvent。
            // 拾取态由上面的武装分支全权处理 —— `SetArmed` 不改 `_collapsed`，IsOpen 仍可能为 true，
            // 故显式排除 `_pmArmedKey`，让安全性不依赖分支顺序。
            if (@event is InputEventMouseButton padMb && padMb.Pressed
                && _activateDragSource == null
                && _pmArmedKey == null
                && _pmPad != null && GodotObject.IsInstanceValid(_pmPad)
                && _pmPad.ContainsGlobalPoint(padMb.GlobalPosition))
                return;

            // 【2026-10-19·cat-1 调度】手牌多选态：左键切换选中 / 右键取消选中。
            // 必须在"手牌拖拽起手"之前接管（否则第一次按下会被当成拖牌）。
            // 没点在手牌上时不吞事件 —— 窗口上的「确认调度 / 不调度」按钮仍要能点。
            if (_handPickActive
                && @event is InputEventMouseButton mullMb && mullMb.Pressed
                && (mullMb.ButtonIndex == MouseButton.Left || mullMb.ButtonIndex == MouseButton.Right))
            {
                var mullHit = PickHandCardAt(mullMb.GlobalPosition);
                if (mullHit?.Instance != null)
                {
                    ToggleHandPick(mullHit.Instance.UID, mullMb.ButtonIndex == MouseButton.Right);
                    AcceptEvent();
                    return;
                }
            }

            // 战斗对抗窗口：点击场上卡分配伤害（左键 +1 / 右键 -1），与单机 Arena._Input 的路由一致
            if (_onlineStrengthWindow != null && GodotObject.IsInstanceValid(_onlineStrengthWindow)
                && @event is InputEventMouseButton strMb && strMb.Pressed
                && (strMb.ButtonIndex == MouseButton.Left || strMb.ButtonIndex == MouseButton.Right))
            {
                bool undo = strMb.ButtonIndex == MouseButton.Right;
                var hitCard = PickFieldCardAt(strMb.GlobalPosition, c => _onlineStrengthWindow.CanPick(c, undo));
                if (hitCard != null)
                {
                    _onlineStrengthWindow.TryAllocate(hitCard, undo ? 2 : 1);
                    AcceptEvent();
                    return;
                }
            }

            // 【2026-09 用户口径 JC062/JC021】**整窗多选**：左键选中/右键取消（窗口保持打开，等"确认/取消"）。
            // 必须在下面的"单击即完成"分支之前接管（否则多选的第一次点击就会被当成"完成选择"回包）。
            if (_onlineMultiPickActive
                && @event is InputEventMouseButton mpMb && mpMb.Pressed
                && (mpMb.ButtonIndex == MouseButton.Left || mpMb.ButtonIndex == MouseButton.Right))
            {
                bool rightClick = mpMb.ButtonIndex == MouseButton.Right;
                // **顺序关键：先判"点在卡上"，再判地区**——地区槽矩形包含其上的卡，顺序反了会把
                // "点角色选角色"误判为"选了地区"（用户实测 JC021："第一个选择了角色，会显示地区（1/1）"）。
                var mpCard = PickFieldCardAt(mpMb.GlobalPosition);
                string mpCardUid = mpCard?.Instance?.UID;
                if (!string.IsNullOrEmpty(mpCardUid)
                    && (_onlineMultiPickCandCards.Contains(mpCardUid) || _onlineMultiPickCards.Contains(mpCardUid)
                        || rightClick))
                {
                    ToggleOnlineMultiPickCard(mpCardUid, rightClick);
                    AcceptEvent();
                    return;
                }
                string mpArea = PickLegalActivationAreaAt(mpMb.GlobalPosition);
                if (string.IsNullOrEmpty(mpArea)) mpArea = FindTargetAreaUidAt(mpMb.GlobalPosition);
                if (!string.IsNullOrEmpty(mpArea))
                    ToggleOnlineMultiPickArea(mpArea, rightClick);
                AcceptEvent();
                return;
            }

            // 【2026-10-30·遏制分配·**点击可达性根因修复**】左键 +1 / 右键 −1 在这里接管。
            //
            // 为什么必须放在 `_Input` 而不只是挂在 `AreaSlot.OnAreaClicked`：
            //  `ArenaOl._Input` **先于** Control 的 `_GuiInput` 执行，而机动/取地区目标那类"点场上地区"
            //  一直是靠本方法里的 `PickLegalActivationAreaAt`（矩形命中）打通的。遏制上一版把
            //  `_activationTargetActive = false` 后只剩 `AreaSlot._GuiInput` 一条路 ⇒ 用户实测
            //  "地区高亮后点击地区毫无反馈"（事件在 GUI 层被上层控件/窗口吃掉，或槽位没拿到点击）。
            //  现在与机动**同一条命中链路**，且 `AcceptEvent()` 只在真的命中候选地区时才吞，
            //  没命中时放行给 GUI（否则提示窗的「确认分配」按钮也点不到）。
            if (_allocRequest != null
                && @event is InputEventMouseButton curbMb && curbMb.Pressed
                && (curbMb.ButtonIndex == MouseButton.Left || curbMb.ButtonIndex == MouseButton.Right))
            {
                string curbArea = PickLegalActivationAreaAt(curbMb.GlobalPosition);
                if (string.IsNullOrEmpty(curbArea)) curbArea = FindTargetAreaUidAt(curbMb.GlobalPosition);
                if (!string.IsNullOrEmpty(curbArea) && _allocCaps.ContainsKey(curbArea))
                {
                    BumpAreaAllocation(curbArea, curbMb.ButtonIndex == MouseButton.Right ? -1 : +1);
                    AcceptEvent();
                    return;
                }
                // 【2026-10-30】没命中地区时**只退出本帧的分发、不吞事件**：
                //  · 退出 ⇒ 遏制期间鼠标不会误触发"激活拖拽起手"等后续分支（那会让角色卡被拖动、分配莫名中断）；
                //  · 不吞 ⇒ 提示窗的「确认分配」按钮、标题栏等 GUI 元素照常收到点击。
                return;
            }

            // 【2026-10-19 修复·JC005】选卡窗（CardPickWindow）打开时，点场上的**候选卡**（cat-1，
            // 如结附于地区的附属）⇒ 等效于窗口内选中同一张卡（`SelectByUid`，只置选中、不提交）。
            // 否则点场上 cat-1 卡会走它的默认点击（单击无订阅/双击激活），表现为"点场上卡无反馈"。
            if (_onlinePickWindow != null && GodotObject.IsInstanceValid(_onlinePickWindow) && _onlinePickWindow.Visible
                && @event is InputEventMouseButton pwMb && pwMb.Pressed && pwMb.ButtonIndex == MouseButton.Left)
            {
                var hitCard = PickFieldCardAt(pwMb.GlobalPosition);
                if (hitCard?.Instance != null && _onlinePickWindow.HasCard(hitCard.Instance.UID))
                {
                    _onlinePickWindow.SelectByUid(hitCard.Instance.UID);
                    GD.Print($"[ArenaOl] 选卡窗打开期间点场上卡 {hitCard.Instance.UID}（等效窗口内选中，不提交）");
                    AcceptEvent();
                    return;
                }
            }

            // 场上点击高亮选目标：左键命中合法目标卡/地区 → 完成选择（经复用的 TargetSelectionWindow.PickFromArena）
            if (_activationTargetActive
                && @event is InputEventMouseButton tsMb && tsMb.Pressed && tsMb.ButtonIndex == MouseButton.Left)
            {
                // 命中合法目标卡则完成选择；未命中不取消（选目标无取消，须点合法目标），吞掉事件避免误拖拽其它卡。
                // 机动等"地区目标"（单机 trigger.IsAreaTarget 分支）同样在此接管：_Input 先于 Control._GuiInput，
                // 故必须在本分支判定地区槽位，否则 AreaSlot._GuiInput 收不到点击。
                string hit = PickLegalActivationTargetAt(tsMb.GlobalPosition);
                if (string.IsNullOrEmpty(hit)) hit = PickLegalActivationAreaAt(tsMb.GlobalPosition);
                if (!string.IsNullOrEmpty(hit) && _onlineTargetWindow != null && GodotObject.IsInstanceValid(_onlineTargetWindow))
                {
                    if (CardGlow.Motion)
                    {
                        if (FindCardUiByUid(hit) is { } card) CardGlow.ConfirmFlash(card);
                        else if (_councilCardUIMap.TryGetValue(hit,out var council)) CardGlow.ConfirmFlash(council);
                        else if (_areaSlots?.Find(a => a.AreaUID == hit)?.GetAreaCardUI() is { } area) CardGlow.ConfirmFlash(area);
                    }
                    _onlineTargetWindow.PickFromArena(hit);
                }
                AcceptEvent();
                return;
            }

            // 【地区行动能力·2026-11】双击地区＝发动该地区的「行动」能力（DQ014/DQ019）。
            // 为什么必须放在 `_Input` 而不是只挂 `AreaSlot.OnAreaDoubleClicked`：`AreaSlot` 在**非选目标态**
            // 会把子节点（地区卡面/半区容器）的 `MouseFilter` 设成 `Stop`（见 `AreaSlot.SyncChildMouseFilters`），
            // 事件被卡面吞掉 ⇒ 根节点的 `_GuiInput` 收不到双击。`_Input` 先于任何 `Control._GuiInput` 执行，
            // 这里是唯一稳定可命中的位置（与上面"地区目标点击"同一理由）。
            if (@event is InputEventMouseButton { Pressed: true, DoubleClick: false, ButtonIndex: MouseButton.Left } firstTap
                && firstTap.Device == InputEvent.DeviceIdEmulation && HandInputFree && !_hoverPreview.ClickPinned)
            {
                var point = firstTap.GlobalPosition;
                var hovered = GetViewport().GuiGetHoveredControl();
                if (hovered == null)
                    hovered = (Control)PickFieldCardAt(point) ?? PickPmAreaAt(point)?.GetAreaCardUI();
                CardPreviewBus.RefreshHoveredCard(_hoverPreview, hovered);
                _hoverPreview.HandlePin(firstTap);
            }
            if (@event is InputEventMouseButton dblMb && dblMb.Pressed && dblMb.DoubleClick
                && dblMb.ButtonIndex == MouseButton.Left
                && ShouldDoubleClickTargetArea(dblMb.GlobalPosition, out var dblSlot))
            {
                OnOnlineAreaDoubleClicked(dblSlot.AreaUID);
                AcceptEvent();
                return;
            }

            // 激活拖拽进行中：吞掉左键；抬起即结算落点（复刻单机 EndActivateDrag）
            if (_activateDragSource != null
                && @event is InputEventMouseButton dragMb && dragMb.ButtonIndex == MouseButton.Left)
            {
                if (!dragMb.Pressed) EndOnlineActivateDrag(dragMb.GlobalPosition);
                AcceptEvent();
                return;
            }

            // 激活拖拽起手：优先于手牌拖拽；仅当命中己方争夺区「可发动」角色卡才成立
            // 【2026-11-03 修复】**双击的第二击不在这里起拖**：双击是"发动能力"的手势，
            // 若被拖拽分支 `AcceptEvent()` 吞掉，`CardUI` 就永远收不到双击（用户实测：
            // 双击有激活能力的争夺区角色毫无反应）。单击（`DoubleClick=false`）拖拽逻辑完全不变。
            if (@event is InputEventMouseButton activateDown && activateDown.Pressed && activateDown.ButtonIndex == MouseButton.Left
                && !activateDown.DoubleClick
                && HandControls.Drag && TryBeginOnlineActivateDragAt(activateDown.GlobalPosition))
            {
                AcceptEvent();
                return;
            }

            // `~` / `` ` `` 键切换 PM 命令输入框可见性（按一下打开、再按一下关闭；
            // 打开时该键被吞掉，因此命令框里不会出现 `~` 字符 —— 与单机 Arena 行为一致）
            if (@event is InputEventKey key && key.Pressed && !key.Echo && IsCommandToggleKey(key))
            {
                ToggleCommandInput();
                AcceptEvent();
            }
        }

        /// <summary>
        /// 命令框开关键判定：物理键位为反引号/波浪线键（`Keycode == 96`，即 `` ` `` / `~` 同键），
        /// 或本次按键产生的字符就是 `~`（非美式键盘布局下的兜底）。
        /// </summary>
        private static bool IsCommandToggleKey(InputEventKey key)
            => (int)key.Keycode == 96 || key.Unicode == '~';

        /// <summary>
        /// 切换 PM 命令输入框可见性（`~` / `` ` `` 键；单机与联机行为一致）。
        /// 打开时清空内容、聚焦并置光标到开头；关闭时释放焦点。面板层级由 `CommandInputZIndex` 保证在最上层。
        /// </summary>
        private void ToggleCommandInput()
        {
            if (_commandInput == null) return;
            bool show = !_commandInput.Visible;
            _commandInput.Visible = show;
            _commandInput.ZIndex = CommandInputZIndex;
            _commandInput.Text = "";

            // 【2026-10-20·用户口径】与单机同一口径：GM 命令框即"卡面提示性文字"总开关（静态开关，全端同步）。
            CardTextVisibility.Set(show);
            GD.Print($"[ArenaOl] GM 命令框{(show ? "打开" : "关闭")} ⇒ 卡面提示性文字同步{(show ? "显示" : "隐藏")}");
            if (show)
            {
                _commandInput.GrabFocus();
                _commandInput.SetCaretLine(0);
                _commandInput.SetCaretColumn(0);
            }
            else
            {
                _commandInput.ReleaseFocus();
            }
        }

        /// <summary>PM 命令输入框的面板层级：战场内最高层（高于卡牌、附属、箭头与卡面悬浮预览）。
        /// 层号统一由 Script.UI.Layers 分配（Godot z_index 上限 4096，旧值 4100 会被截断）。</summary>
        private const int CommandInputZIndex = Layers.CommandInput;

        /// <summary>
        /// 左键按在命令框**之外**时，主动把焦点从命令框上摘掉。
        ///
        /// 【为什么需要】`ToggleCommandInput` 打开时会 `GrabFocus()`。战场上的卡牌、堆叠面板、
        /// 争夺区槽位**都不是 focusable 的 `Control`**，点它们不会让焦点转移 ⇒
        /// `GetViewport().GuiGetFocusOwner()` 永远是那个 `TextEdit` ⇒ `_UnhandledKeyInput` 里
        /// "正在文本框输入就不拦"的守卫把空格 / F1 / F2 统统放掉，表现为
        /// 「命令框一开，视角就切不动、也让不过」（用户 2026-10-27 报的现象）。
        ///
        /// 玩家点框外本来就意味着"回到战场操作"，所以这里**只摘焦点、不吞事件**：
        /// 该次点击仍要正常落到卡牌/按钮上（故本方法无返回值、不改事件状态）。
        /// 点框内则保持焦点，继续编辑。
        /// </summary>
        private void ReleaseCommandInputFocusOnClickOutside(Vector2 globalPos)
        {
            // 【2026-11-11】PM 面板（F3）里的 LineEdit 与命令框同样"点别处不会自动失焦"：
            // 由面板按"落点是否在该输入框矩形内"自行摘焦点。必须放在最前面 —— 下面
            // 命令框不可见 / 无焦点时会提前 return，而 PM 面板展开时命令框通常正是不可见的。
            // 拾取态与命令框同口径：不摘（点了卡回填槽位，输入框不该失焦断开 IME）。
            if (_pmArmedKey == null && _pmPad != null && GodotObject.IsInstanceValid(_pmPad))
                _pmPad.ReleaseLineEditFocusOnClickOutside(globalPos);

            if (_commandInput == null || !GodotObject.IsInstanceValid(_commandInput)) return;
            // 【PmPad·P1】拾取态下"点场上卡"是**回填槽位**，不是"回到战场操作"：
            // 这里若照常摘焦点，面板输入框会失焦、IME 断开、连打第二条命令要重新点框。
            // 早退放在**函数体内**而不是 `_Input` 的调用点——调用点那行字面量与顺序被
            // `ArenaInputFocusTests.TestFocus_键盘守卫源码契约` 用 IndexOf 锁死了。
            if (_pmArmedKey != null) return;
            if (!_commandInput.Visible || !_commandInput.HasFocus()) return;
            if (_commandInput.GetGlobalRect().HasPoint(globalPos)) return;   // 框内点击：继续编辑
            _commandInput.ReleaseFocus();
            GD.Print("[ArenaOl] 命令框失焦（点击落在框外）⇒ 空格让过 / F1·F2 切视角恢复生效");
        }

        // ==================== PM 面板（P0/P1）：创建 / 拾取 / 执行 ====================

        private void OpenMatchSettings()
        {
            if (HistoryMustYield() || _choicesAwaitingPresentation.Count > 0) return;
            CancelHandPress();
            _historyDrawer?.Close();
            CollapseHoverPeeks();
            _hoverPreview?.HidePreview();
            if (_matchSettings == null)
            {
                _matchSettings = new SettingsWindow { Name = "SettingsWindow", Visible = false };
                AddChild(_matchSettings);
            }
            if (!_matchSettings.Visible) WindowCenter.PopupCentered(_matchSettings);
        }

        /// <summary>
        /// 创建 PM 面板并接上三个回调。**放在 `_Ready` 最后**：面板要读 `_areaSlots` 数量、
        /// 要挂到本节点下参与同一套层级（`Layers.PmPad`）。
        /// </summary>
        private void CreatePmPad()
        {
            _pmPad = new Script.UI.Pm.PmPad { Name = "PmPad" };
            _pmPad.Opening += () => _historyDrawer?.Close();
            _historyDrawer.Opening += () => { if (_pmPad.IsOpen) _pmPad.SetCollapsed(true); };
            AddChild(_pmPad);
            _pmPad.ExecuteRequested = OnPmExecute;
            _pmPad.PickRequested = OnPmPickRequested;
            _pmPad.CancelRequested = DisarmPmPick;
            _pmPad.SetDefaultPlayer(_actingSeat);
            _pmPad.SetAreaCount(_areaSlots.Count);
            _pmPad.SetDeckDefaultCode(ResolvePmDeckCodeDefault());
            _pmPad.RestoreLayout();

            _settingsButton = new Button
            {
                Name = "SettingsButton", Text = "设置", FocusMode = FocusModeEnum.None,
                MouseForcePassScrollEvents = false, ZIndex = Layers.PmPad, ZAsRelative = false
            };
            AddChild(_settingsButton);
            MatchHistoryDrawer.PlaceEntry(_settingsButton, MatchHistoryDrawer.Tool.Settings);
            _settingsButton.Pressed += OpenMatchSettings;
            GD.Print($"[PmPad] 面板已就绪（收起态；地区 {_areaSlots.Count} 个，执行身份 P{_actingSeat}）");
        }

        /// <summary>
        /// 【2026-11-29·用户口径】PM「找牌」卡号槽的默认值＝**卡组内第一张卡的模板编号**。
        ///
        /// 两级来源（先精确、后退化）：
        ///  ① 快照里**看得见**牌库顶那张卡的模板时（未过滤视角 / LC001 检视授权），用真顶牌编号；
        ///  ② 牌库对双方隐藏（常态）⇒ 退回本场卡组文件的第一个条目（见 `PmDeckCodeDefault`）。
        /// 取不到就返回 null —— 面板保持空框，绝不填一个凭空的编号（那样点执行必然报"卡组里没有"）。
        /// </summary>
        private string ResolvePmDeckCodeDefault()
        {
            var zone = _matchClient?.ClientZoneManager;
            if (zone != null)
            {
                var deck = zone.GetZoneCards(CardZone.Deck, _actingSeat);
                if (deck != null && deck.Count > 0)
                {
                    string uid = deck[0]?.PlayerTemplate?.UID;
                    if (!string.IsNullOrEmpty(uid)) return Script.IO.CardCode.FromUid(uid);
                }
            }
            return Script.UI.Pm.PmDeckCodeDefault.Resolve();
        }

        /// <summary>F3：展开/收起 PM 面板（与 `~` 的文本框互不替代：一个是点选，一个是敲脚本）。</summary>
        private void TogglePmPad()
        {
            if (_pmPad == null || !GodotObject.IsInstanceValid(_pmPad)) return;
            _pmPad.SetAreaCount(_areaSlots.Count);
            // 【2026-11-29】每次展开都刷新一次默认卡号：抽过牌 / 换过视角后"卡组第一张"可能已经不同。
            // 面板侧只在"用户没改过卡号"时才写（见 PmPad.SetDeckDefaultCode），不会冲掉手输的值。
            _pmPad.SetDeckDefaultCode(ResolvePmDeckCodeDefault());
            _pmPad.Toggle();
            if (!_pmPad.IsOpen) DisarmPmPick();
            GD.Print($"[PmPad] 面板{(_pmPad.IsOpen ? "展开" : "收起")}");
        }

        /// <summary>面板请求执行一行命令：**走与 `~` 文本框完全相同的上行通道**（服务端权威执行）。</summary>
        private void OnPmExecute(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) { _pmPad?.ShowReceipt(false, "空命令"); return; }
            if (_matchClient == null)
            {
                _pmPad?.ShowReceipt(false, "未连接对局：PM 命令必须经服务端执行");
                GD.Print("[PmPad] 忽略执行：无对局会话");
                return;
            }
            bool sent = SendPMBatch(line);
            if (!sent) { _pmPad?.ShowReceipt(false, PmPermissionHint); return; }
            _pmPad?.PushHistory(line);
            // 成功与否只能由服务端裁决：这里只回"已上行"，失败原因经 OnClientIntentRejected 回填
            _pmPad?.ShowReceipt(true, $"已上行：{line}（被拒绝时原因显示在这里）");
        }

        /// <summary>
        /// 面板点了某个槽位的「选卡 / 点选地区」：进入武装态。
        /// 再点同一个槽位＝取消（避免"想取消只能按 Esc"）。
        /// </summary>
        private void OnPmPickRequested(string fullKey, Script.UI.Pm.PmSlotKind kind)
        {
            if (string.IsNullOrEmpty(fullKey)) return;
            bool same = string.Equals(_pmArmedKey, fullKey, StringComparison.Ordinal);
            DisarmPmPick();
            if (same) { GD.Print("[PmPad] 取消拾取（再次点击同一槽位）"); return; }

            _pmArmedKey = fullKey;
            _pmArmedKind = kind;
            HighlightPmCandidates(kind, true);
            _pmPad?.ApplyArmedVisual(fullKey, true);
            _pmPad?.SetArmed(true, kind);
            GD.Print($"[PmPad] 进入拾取态：{fullKey}（{DescribePmSlotKind(kind)}）");
        }

        /// <summary>拾取态的可读名（日志/横幅用）。</summary>
        private static string DescribePmSlotKind(Script.UI.Pm.PmSlotKind kind)
            => kind switch
            {
                Script.UI.Pm.PmSlotKind.Area => "地区",
                Script.UI.Pm.PmSlotKind.CardOrArea => "卡或地区",
                _ => "卡",
            };

        /// <summary>退出拾取态：清描边、恢复面板、丢掉武装标记（已填的值不清）。</summary>
        private void DisarmPmPick()
        {
            if (_pmArmedKey == null
                && _pmHighlightedCards.Count == 0
                && _pmHighlightedCouncil.Count == 0
                && _pmHighlightedAreas.Count == 0) return;

            string key = _pmArmedKey;
            _pmArmedKey = null;
            HighlightPmCandidates(_pmArmedKind, false);
            if (key != null) _pmPad?.ApplyArmedVisual(key, false);
            _pmPad?.SetArmed(false);
            GD.Print("[PmPad] 退出拾取态");
        }

        /// <summary>战场候选描金（拾取态的第三重可见性）。只描"该类槽位能填的东西"：
        /// 选卡时描卡、选地区时描地区槽；`CardOrArea`（结附/封印目标）两样都描。
        /// 不混着描（否则满屏金光＝没有信息）。</summary>
        private void HighlightPmCandidates(Script.UI.Pm.PmSlotKind kind, bool on)
        {
            bool wantAreas = on && (kind == Script.UI.Pm.PmSlotKind.Area
                                    || kind == Script.UI.Pm.PmSlotKind.CardOrArea);
            bool wantCards = on && (kind == Script.UI.Pm.PmSlotKind.Card
                                    || kind == Script.UI.Pm.PmSlotKind.CardOrArea);

            if (wantAreas)
            {
                foreach (var slot in _areaSlots)
                {
                    if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                    slot.SetHighlight(true);
                    _pmHighlightedAreas.Add(slot);
                }
            }
            if (wantAreas && !wantCards) return;

            if (wantCards)
            {
                foreach (var kv in _cardUIMap)
                {
                    var ui = kv.Value;
                    if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                    if (!ui.Visible) continue;
                    ui.SetTargetHighlight(true);
                    _pmHighlightedCards.Add(ui);
                }
                foreach (var kv in _councilCardUIMap)
                {
                    var ui = kv.Value;
                    if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                    ui.SetTargetHighlight(true);
                    _pmHighlightedCouncil.Add(ui);
                }
                return;
            }

            foreach (var ui in _pmHighlightedCards)
                if (ui != null && GodotObject.IsInstanceValid(ui)) ui.SetTargetHighlight(false);
            _pmHighlightedCards.Clear();
            foreach (var ui in _pmHighlightedCouncil)
                if (ui != null && GodotObject.IsInstanceValid(ui)) ui.SetTargetHighlight(false);
            _pmHighlightedCouncil.Clear();
            foreach (var slot in _pmHighlightedAreas)
                if (slot != null && GodotObject.IsInstanceValid(slot)) slot.SetHighlight(false);
            _pmHighlightedAreas.Clear();
        }

        /// <summary>拾取态的左键落点处理。命中→回填并退出；未命中→只提示，**不退出**（点空不该丢武装）。</summary>
        private void HandlePmPick(Vector2 globalPos)
        {
            string key = _pmArmedKey;
            if (key == null) return;

            if (_pmArmedKind == Script.UI.Pm.PmSlotKind.Area)
            {
                var slot = PickPmAreaAt(globalPos);
                if (slot == null) { _pmPad?.ShowReceipt(false, "没点中地区：点地区槽位矩形内任意处"); return; }
                _pmPad?.ShowReceipt(true, $"已填入：地区 {slot.AreaIndex}");
                _pmPad?.FillSlot(key, slot.AreaIndex.ToString());
                DisarmPmPick();
                return;
            }

            // ⓪ 展开的浮窗（附属区 / 封印区 / 墓地区 / 资产区）：这类卡被折叠成角标或堆叠后，
            //    场上已经没有可命中矩形，必须先问面板自己。
            //
            // 【2026-11-30·用户口径】**只有落点在浮窗自己身上时**才由它回答。
            // 此前是无条件先问 `MemberUidAt` —— 浮窗只要开着（悬停宿主的角标胶囊就会开），
            // 用户点宿主卡时也会先被浮窗"抢"走一次判定，而浮窗的成员槽在宿主上方、`ContainsGlobalPoint`
            // 又并入成员整卡浮层 ⇒ 命中路径变成"点角色/秘社/附属，却填了它附属区/封印区里的卡"。
            // 现在的口径是：**点谁就是谁** —— 点宿主卡填宿主自己，要选被折叠的卡就点浮窗里那张。
            var peek = _badgePeek;
            if (peek != null && GodotObject.IsInstanceValid(peek) && peek.ContainsGlobalPoint(globalPos))
            {
                string peekUid = peek.MemberUidAt(globalPos);
                if (string.IsNullOrEmpty(peekUid))
                {
                    _pmPad?.ShowReceipt(false, "点在浮窗空白处：要点到具体的卡面上");
                    return;
                }
                _pmPad?.ShowReceipt(true, $"已填入：{peekUid}（悬浮窗内）");
                _pmPad?.FillSlot(key, peekUid);
                DisarmPmPick();
                return;
            }

            // ① 牌库面板：整块只有卡背与数量，没有可点的卡面 ⇒ 口径是"等效牌库顶那张"
            string deckTop = PickPmDeckTopUidAt(globalPos, out int deckSeat);
            if (deckSeat > 0)
            {
                if (string.IsNullOrEmpty(deckTop))
                {
                    _pmPad?.ShowReceipt(false, $"P{deckSeat} 牌库是空的：没有顶牌可填");
                    return;
                }
                _pmPad?.ShowReceipt(true, $"已填入：{deckTop}（P{deckSeat} 牌库顶）");
                _pmPad?.FillSlot(key, deckTop);
                DisarmPmPick();
                return;
            }

            // ② 墓地面板：与牌库同口径的"整块＝一张卡"，取**墓地最上面那张**（见 PickPmGraveTopUidAt）。
            //    只在浮窗没命中时才走到这里：墓地里有两张以上时鼠标一悬停就会展开列表，
            //    点其中具体某张仍由上面的 `MemberUidAt` 精确填（那是更细的口径，不能抢）。
            string graveTop = PickPmGraveTopUidAt(globalPos, out int graveSeat);
            if (graveSeat > 0)
            {
                if (string.IsNullOrEmpty(graveTop))
                {
                    _pmPad?.ShowReceipt(false, $"P{graveSeat} 墓地是空的：没有可填的卡");
                    return;
                }
                _pmPad?.ShowReceipt(true, $"已填入：{graveTop}（P{graveSeat} 墓地最上面一张）");
                _pmPad?.FillSlot(key, graveTop);
                DisarmPmPick();
                return;
            }

            // ③ 场上**真正画出来的**卡：角色 / 秘社 / 附属 / 封印 / 资产 / 己方手牌。
            // 【2026-11-30·用户口径】点中哪张就填哪张的实例 UID —— 折叠成角标的附属/封印
            // 不在直接命中范围内（它们的节点 `Visible=false`、位置被摆到宿主中心，
            // 旧实现会"透过"宿主把它们填进去，见 `PickPmDirectUidAt` 的注释）。
            string uid = PickPmDirectUidAt(globalPos);
            if (!string.IsNullOrEmpty(uid))
            {
                _pmPad?.ShowReceipt(true, $"已填入：{uid}");
                _pmPad?.FillSlot(key, uid);
                DisarmPmPick();
                return;
            }

            // ④ `CardOrArea`（结附/封印的目标槽）：卡没命中 ⇒ 再看地区卡/地区槽，
            //    填「地区 N」（拼装器据此改写成 attacharea / sealarea）。
            if (_pmArmedKind == Script.UI.Pm.PmSlotKind.CardOrArea)
            {
                var area = PickPmAreaAt(globalPos);
                if (area != null)
                {
                    _pmPad?.ShowReceipt(true, $"已填入：地区 {area.AreaIndex}（按地区处理：结附/封印于该地区）");
                    _pmPad?.FillSlot(key, Script.UI.Pm.PmPadSpecs.AreaRefToken(area.AreaIndex));
                    DisarmPmPick();
                    return;
                }
            }

            _pmPad?.ShowReceipt(false, _pmArmedKind == Script.UI.Pm.PmSlotKind.CardOrArea
                ? "没点中：场上卡 / 秘社卡 / 地区卡 / 手牌 / 牌库（顶牌）/ 墓地（第一张）/ 展开的浮窗都能点"
                : "没点中卡：场上卡 / 秘社卡 / 手牌 / 牌库（顶牌）/ 墓地（第一张）/ 展开的浮窗都能点");
        }

        /// <summary>
        /// PM 专用拾取（牌库）：点牌库面板＝**牌库顶那张**的实例 UID（`seat` 回填命中的座位，0＝没点中）。
        ///
        /// 为什么不能从 `_cardUIMap` 抓：牌库在客户端是一叠**卡背**（`OnlineDeckZone` 用 `Setup(null)`
        /// 建的空卡面），既没有 `CardInstance`，也没有可命中的卡面矩形。
        /// 但快照条目带 `StableId`（信息隔离只抹 `Uid`，不抹稳定身份），而服务端建实例时
        /// `UID` 就是 `inst_{StableId}`（`CardManager.CreateCardInstance`：`inst_{_nextUID++}` 后
        /// `StableId = _nextUID - 1`）⇒ 用它能精确还原成 PM 命令认的那个 token，
        /// 不会退化成"桶内第几张"这种一抽牌就错位的写法。
        /// 桶序＝**自顶向下**（`DeckManager` 取 `[0]` 作抽牌口）。
        /// </summary>
        private string PickPmDeckTopUidAt(Vector2 globalPos, out int seat)
        {
            seat = 0;
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return null;

            for (int s = 1; s <= 2; s++)
            {
                var panel = DeckZoneOf(s);
                if (panel == null || !GodotObject.IsInstanceValid(panel)) continue;
                if (!panel.GetGlobalRect().HasPoint(globalPos)) continue;

                seat = s;
                var cards = zone.GetZoneCards(CardZone.Deck, s);
                if (cards == null || cards.Count == 0) return null;
                // 桶序＝自顶向下 ⇒ `[0]` 就是牌库顶。还原成实例 UID 的规则统一放在
                // `PmPadSpecs.InstUidOf`（隐藏占位靠 `StableId` 还原，见那里的注释）。
                return Script.UI.Pm.PmPadSpecs.InstUidOf(cards[0]);
            }
            return null;
        }

        /// <summary>
        /// 【2026-11-29·用户口径】PM 专用拾取（墓地）：点墓地面板＝**墓地最上面那张**的实例 UID
        /// （`seat` 回填命中的座位，0＝没点中）。与"点卡组＝牌库顶"完全同口径，理由也相同：
        ///
        ///  · 墓地面板只有 100×140，卡按 `PileStep` 错位叠放，命中矩形互相压住 ⇒ "点一张具体卡"
        ///    在没开浮窗时根本判不准（浮窗一悬停就展开，具体某张由
        ///    `CardBadgePeek.MemberUidAt` 精确回答，那条路优先）；
        ///  · 只剩一张卡时 `TickPilePeek` 的 `list.Count &lt; 2` 门槛故意不弹浮窗（一张卡不值得弹）
        ///    ⇒ 那张卡此前**完全无法被 PM 选中**，只能手打 UID。这是本条要补的缺口。
        ///
        /// 🔴 **取"最上面那张"＝桶尾，不是桶首**（2026-11-29 用户口径修正）：
        ///   `GraveyardZone.ArrangeCards` 按加入顺序逐张错位叠放并 `ZIndex = i` ⇒ **后加入的盖在上面**，
        ///   也就是玩家眼里"最上方那张"、规则上的"墓地顶"（最近一次进墓地的那张）。
        ///   先前取的是 `[0]`（最早进墓地、被压在**最底下**的那张），与直觉相反，已改。
        ///   隐藏占位（对手区域）仍要经 `PmPadSpecs.InstUidOf` 用 `StableId` 还原成 `inst_N`。
        /// </summary>
        private string PickPmGraveTopUidAt(Vector2 globalPos, out int seat)
        {
            seat = 0;
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return null;

            for (int s = 1; s <= 2; s++)
            {
                var panel = GraveZoneOf(s);
                if (panel == null || !GodotObject.IsInstanceValid(panel)) continue;
                if (!GravePileContains(panel, globalPos)) continue;

                seat = s;
                var cards = zone.GetGraveyardCards(s);
                if (cards == null || cards.Count == 0) return null;
                return Script.UI.Pm.PmPadSpecs.InstUidOf(cards[cards.Count - 1]);
            }
            return null;
        }

        /// <summary>落点是否在"墓地这一摞"上：面板矩形 ∪ 每张卡的矩形。
        /// 卡按 `PileStep` 错位铺开会超出面板本体（与 `TryGravePile` 的判定同源）。</summary>
        private static bool GravePileContains(Control panel, Vector2 globalPos)
        {
            if (panel.GetGlobalRect().Grow(8f).HasPoint(globalPos)) return true;
            foreach (Node ch in panel.GetChildren())
            {
                if (ch is not CardUI c || !GodotObject.IsInstanceValid(c)) continue;
                if (c.GetGlobalRect().HasPoint(globalPos)) return true;
            }
            return false;
        }

        /// <summary>
        /// PM 专用拾取：**点中哪张卡就是哪张卡**（角色 / 秘社 / 附属 / 封印 / 资产 / 己方手牌）。
        ///
        /// 【2026-11-30·用户口径】两条口径修正（原实现是"组合已有命中函数"，见下方历史注释）：
        ///
        ///  ① **只认真正画在画面上的卡**（`Visible &amp;&amp; IsVisibleInTree`）。
        ///     被折叠成宿主角标的附属/封印虽然还留在 `_cardUIMap` 里，但节点 `Visible=false`、
        ///     位置被 `CollapseToHostBadge` 摆到**宿主中心**、尺寸仍是整张卡 ⇒ 旧实现靠
        ///     `PickFieldCardAt`（它不看 `Visible`）会"透过"宿主命中它们：点角色/秘社/附属，
        ///     填进来的却是它附属区/封印区里的某张卡（用户明确报"不要默认选中附属区的卡或者封印区的卡"）。
        ///     现在它们只能从**展开的浮窗**里点（`CardBadgePeek.MemberUidAt`，那条路仍在前）。
        ///
        ///  ② **区域白名单按"能画在桌上"的口径重写**：争夺区 / 附属 / 封印 / 资产 / 己方手牌。
        ///     旧实现第一步只问 `PickFieldCardAt`（AreaZone/AttachedZone/AssetZone）——它**不含秘社**，
        ///     而秘社上的附属恰恰被折到秘社中心 ⇒ 点秘社永远先命中那张附属。现在秘社在同一套
        ///     "取 ZIndex 最高者"的比较里参与，谁画在上面就是谁。
        ///
        /// 己方手牌仍按 `PickHandCardAt` 的口径只认 `OwnerId == _viewSeat`：对手手牌在快照里是
        /// `hidden_*` 占位，填进 PM 命令必然被服务端拒，给用户一个"能点但一定失败"的入口没有意义。
        /// </summary>
        private string PickPmDirectUidAt(Vector2 globalPos)
        {
            string best = null;
            int bestZ = int.MinValue;

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (!IsPmDrawnCardUI(ui)) continue;
                var zone = ui.Instance.CurrentZone;
                bool pickable = zone == CardZone.AreaZone || zone == CardZone.AttachedZone
                             || zone == CardZone.SealedZone || zone == CardZone.AssetZone
                             || zone == CardZone.Hand || zone == CardZone.ScoreZone;
                if (!pickable) continue;
                if (zone == CardZone.Hand && ui.Instance.OwnerId != _viewSeat) continue;
                if (!HitVisibleBoardControl(ui, globalPos)) continue;
                if (ui.ZIndex >= bestZ) { bestZ = ui.ZIndex; best = ui.Instance.UID; }
            }

            foreach (var kv in _councilCardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (!ui.Visible || !ui.IsVisibleInTree()) continue;
                if (!ui.GetVisualGlobalRect().HasPoint(globalPos)) continue;
                if (ui.ZIndex > bestZ) { bestZ = ui.ZIndex; best = ui.Instance.UID; }
            }

            return best;
        }

        /// <summary>
        /// 卡 UI 是否**真的画在画面上**（拾取用的判据）。
        ///
        /// `Visible` 是本地开关（`HideCollapsed` 把折叠卡设 false），`IsVisibleInTree` 再覆盖
        /// "父节点隐藏"的情形；隐藏占位（`IsHidden`）也不许被选中 —— 它填不出一条能执行的命令。
        /// </summary>
        private static bool IsPmDrawnCardUI(CardUI ui)
        {
            if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) return false;
            if (ui.Instance.IsHidden) return false;
            return ui.Visible && ui.IsVisibleInTree();
        }

        /// <summary>PM 专用拾取（地区）：按槽位矩形命中，返回 1 起的槽位序号来源。</summary>
        private AreaSlot PickPmAreaAt(Vector2 globalPos)
        {
            if (!AreaViewportContains(globalPos)) return null;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                if (slot.ContainsGlobalPoint(globalPos)) return slot;
            }
            return null;
        }

        /// <summary>
        /// 【2026-11-03 修复】双击落点该判给"**地区**"还是"**卡**"——**唯一判定**（生产与测试共用）。
        ///
        /// 为什么必须有这条：地区槽位矩形（480×540）把站在其中的卡**整个包住**，
        /// 旧写法只看 `PickPmAreaAt` ⇒ 双击争夺区里的任何角色都会被判成"双击地区"并 `AcceptEvent()`
        /// **吞掉事件**，`CardUI._GuiInput` 永远收不到双击 ⇒ 用户实测"JC024 双击完全无法激活"
        /// （即使拖拽侧已修好：事件在这一步就被吃掉了，双击链路根本没被触达）。
        ///
        /// 判据：**卡优先**。命中了场上卡（争夺区/附属/资产）⇒ 归卡（双击激活 / 附属激活各有链路）；
        /// 只有落点在地区上、且**没压到任何卡**时才算"双击地区"（地区行动能力仍可双击地区卡面发动）。
        /// </summary>
        private bool ShouldDoubleClickTargetArea(Vector2 globalPos, out AreaSlot slot)
        {
            slot = null;
            if (PickFieldCardAt(globalPos)?.Instance != null) return false;   // 压在卡上 ⇒ 归卡，不吞事件
            slot = PickPmAreaAt(globalPos);
            return slot != null && !string.IsNullOrEmpty(slot.AreaUID);
        }

        /// <summary>【测试观测口】双击落点是否会被"地区双击"分支接管（false＝放行给卡 UI）。</summary>
        internal bool ShouldDoubleClickTargetAreaForTest(Vector2 globalPos)
            => ShouldDoubleClickTargetArea(globalPos, out _);

        /// <summary>【测试观测口】落点是否压在场上卡上（与 `ShouldDoubleClickTargetArea` 同一命中口径）。</summary>
        internal bool HasFieldCardAtForTest(Vector2 globalPos)
            => PickFieldCardAt(globalPos)?.Instance != null;

        /// <summary>场上选目标命中：返回点击位置下 ZIndex 最高的合法目标卡 UID（无则 null）。
        /// 候选同时覆盖玩家卡（`_cardUIMap`）与**秘社**（`_councilCardUIMap`）——两者共用同一 ZIndex 比较。</summary>
        private string PickLegalActivationTargetAt(Vector2 globalPos)
        {
            string best = null;
            int bestZ = int.MinValue;
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (!_activationLegalCardUids.Contains(ui.Instance.UID)) continue;
                if (HitVisibleBoardControl(ui, globalPos) && ui.ZIndex > bestZ)
                {
                    bestZ = ui.ZIndex;
                    best = ui.Instance.UID;
                }
            }
            foreach (var kv in _councilCardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (!_activationLegalCardUids.Contains(ui.Instance.UID)) continue;
                if (ui.GetVisualGlobalRect().HasPoint(globalPos) && ui.ZIndex > bestZ)
                {
                    bestZ = ui.ZIndex;
                    best = ui.Instance.UID;
                }
            }
            return best;
        }

        /// <summary>【2026-09】秘社目标高亮开关（与玩家卡 `SetTargetHighlight` 同款视觉）。
        /// 秘社在 `_councilCardUIMap` 里，`OpenOnlineTargetSelectionWindow` 的卡片循环覆盖不到它。</summary>
        private void HighlightOnlineCouncilTargets(bool on)
        {
            foreach (var kv in _councilCardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (_activationLegalCardUids.Contains(ui.Instance.UID)) ui.SetTargetHighlight(on);
            }
        }

        /// <summary>场上选目标命中（地区）：返回点击位置下的合法目标地区 UID（无则 null）。
        /// 对齐单机 `TriggerInteractionCoordinator._targetIsArea` 的"点高亮地区"分支（判定范围为整个槽位矩形）。</summary>
        private string PickLegalActivationAreaAt(Vector2 globalPos)
        {
            if (_activationLegalAreaUids.Count == 0 || _areaSlots == null || !AreaViewportContains(globalPos)) return null;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                if (!_activationLegalAreaUids.Contains(slot.AreaUID)) continue;
                if (slot.ContainsGlobalPoint(globalPos)) return slot.AreaUID;
            }
            return null;
        }

        private bool TryOpenCovertAction(CardUI ui)
        {
            var card = ui?.Instance;
            if (card == null || !card.IsCovert || card.IsHidden || card.ControllerId != _viewSeat ||
                _actingSeat != _viewSeat || !HandInputFree || _maskMode != MaskMode.None ||
                _matchClient?.LastSnapshot is not { ActionWindowLocked: false } snap ||
                snap.PriorityPlayerId != _viewSeat || snap.View?.ViewerPlayerId != _viewSeat ||
                !IsActivatableForClient(card)) return false;
            var effects = CollectOnlineActivateAbilities(card);
            effects.RemoveAll(e => !e.RequireSourceCovert || IsActivationEffectDisabled(card, e));
            if (effects.Count == 0) return false;
            var uid = card.UID;
            int seat = _viewSeat, version = card.VersionId;
            bool StillCurrent()
            {
                _activationSelectionBusy = false;
                return GodotObject.IsInstanceValid(ui) && ui.Instance == card && card.UID == uid &&
                    _viewSeat == seat && _actingSeat == seat && card.VersionId == version &&
                    card.IsCovert && !card.IsHidden && card.ControllerId == _viewSeat &&
                    _matchClient?.LastSnapshot?.PriorityPlayerId == _viewSeat && !_matchClient.LastSnapshot.ActionWindowLocked;
            }
            var options = new List<ActivationChoiceItem>();
            if (global::CardManager.IsCovertOnFieldForPaidReveal(card))
                options.Add(new ActivationChoiceItem { Label = "正常付费现身",
                    OnChosen = () => { if (StillCurrent()) OnCovertRevealRequested(ui); } });
            foreach (var ability in effects)
                options.Add(new ActivationChoiceItem {
                    Label = "暗藏者行动 · " + GetActivationAbilityLabel(ability),
                    OnChosen = () => {
                        if (StillCurrent() && IsActivatableForClient(card) && !IsActivationEffectDisabled(card, ability))
                            ChooseActivationAbility(card, ability);
                    }
                });
            _hoverPreview?.HidePreview();
            OpenOnlineChoiceWindow(options);
            return true;
        }

        private void ShowPaidRevealDenied(CardUI ui)
        {
            if (ui?.Instance is not { } card || card.ControllerId != _viewSeat || _noticeWindowOpen) return;
            string reason = ClientLegalityView?.PaidRevealBlockReasons?.GetValueOrDefault(card.UID)
                ?? _matchClient?.ClientTurnManager?.PaidRevealBlockReason(card)
                ?? "当前卡牌效果限制了付费现身";
            ShowNoticeWindow("暗藏者无法现身：" + reason);
        }

        /// <summary>暗藏者双击现身：上行 RevealCovert 意图，服务端权威裁决。</summary>
        private void OnCovertRevealRequested(CardUI cardUI)
        {
            HealStaleLocalModalFlag();
            if (_activationSelectionBusy || _noticeWindowOpen) { GD.Print($"[ArenaOl] ⏸ 交互被本地模态吞掉（busy={_activationSelectionBusy} notice={_noticeWindowOpen}）→ 已提示并自愈检查"); return; }   // 本地模态：效果选择/选目标/提示窗期间禁止现身暗藏
            if (cardUI?.Instance == null || _matchClient == null) return;
            if (cardUI.Instance.ControllerId != _viewSeat) return;   // 输入隔离：只能现身自己的暗藏
            if (IsPaidRevealBlockedForClient(cardUI.Instance)) { ShowPaidRevealDenied(cardUI); return; }
            if (_matchClient.LastSnapshot is { } snap && (snap.ActionWindowLocked || snap.PriorityPlayerId != _viewSeat))
            {
                ShowNoticeWindow(snap.ActionWindowLocked ? "暗藏者无法现身：请等待当前选择或结算完成" : "暗藏者无法现身：当前没有行动权");
                return;
            }
            _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.RevealCovert, cardUI.Instance.UID);
            GD.Print($"[ArenaOl] 上行 RevealCovert: {cardUI.Instance.PlayerTemplate?.CardName}");
        }

        /// <summary>
        /// 【2026-09 防御加固·用户实测"偶发：卡有高亮但双击无反应"】
        /// `_activationSelectionBusy` 是"本地模态"标志（决策期间禁止再起手/让过/结束回合）。
        /// 它由各窗口的回调复位；一旦某条异常路径（窗口被快照重建释放、回包丢失、取消链断裂…）
        /// 让它**残留为 true 而实际已无任何决策窗口存活**，该玩家的双击/激活就会被**永久静默吞掉**
        /// （用户实测：卡有高亮、双击没弹窗也没反应，且**偶发、难以复现**）。
        /// 故在双击入口做**自愈**：若标志为真但**没有任何存活的决策窗口**，判定为残留 → 复位后继续处理本次双击。
        /// 只在"确实没有任何窗口"时复位，因此不影响任何正常的模态保护。
        /// </summary>
        private bool HistoryMustYield() =>
            _activationSelectionBusy || _noticeWindowOpen
            || (GodotObject.IsInstanceValid(_historyDragSource) && _historyDragSource.IsDragging)
            || _pmArmedKey != null || HasLiveLocalDecisionWindow();

        private bool HasLiveLocalDecisionWindow()
        {
            if (_activationTargetActive) return true;                       // 场上点选目标状态机
            if (_activateDragSource != null) return true;                   // 激活拖拽进行中
            if (_onlineChoiceWindow != null && GodotObject.IsInstanceValid(_onlineChoiceWindow)) return true;
            if (_onlineTargetWindow != null && GodotObject.IsInstanceValid(_onlineTargetWindow) && _onlineTargetWindow.Visible) return true;
            if (_onlinePayOrTapWindow != null && GodotObject.IsInstanceValid(_onlinePayOrTapWindow)) return true;
            if (_onlineInvestigationWindow != null && GodotObject.IsInstanceValid(_onlineInvestigationWindow)) return true;
            // 【2026-12-01·NW06】触发排序窗也是**存活的决策窗口**：漏了它，`HealStaleLocalModalFlag`
            // 会把排序期间的 `_activationSelectionBusy` 判成"无窗口的残留"并复位 ⇒ 排序还没排完，
            // 玩家就能拖出一张牌、开出一个选目标窗，两个模态互相顶替（实测日志：排序窗刚打开，
            // 紧接着"检测到本地模态标志残留 → 已自愈复位"，然后 PlayCard 一路发到服务端）。
            if (_onlineTriggerOrderWindow != null && GodotObject.IsInstanceValid(_onlineTriggerOrderWindow)
                && _onlineTriggerOrderWindow.Visible) return true;
            if (_noticeWindow != null && GodotObject.IsInstanceValid(_noticeWindow)) return true;
            if (_choicePromptPanel != null && GodotObject.IsInstanceValid(_choicePromptPanel)) return true;
            return _onlineCombatWindowOpen;
        }

        /// <summary>见 <see cref="HasLiveLocalDecisionWindow"/>：残留标志自愈。</summary>
        private void HealStaleLocalModalFlag()
        {
            // 提示窗标志同理：窗口已不存在（异常/被快照重建释放）却仍为 true → 复位
            if (_noticeWindowOpen && (_noticeWindow == null || !GodotObject.IsInstanceValid(_noticeWindow)))
            {
                GD.PrintErr("[ArenaOl] ⚠ 检测到「提示窗打开」标志残留（窗口已不存在）→ 已自愈复位");
                _noticeWindowOpen = false;
            }
            if (!_activationSelectionBusy) return;
            if (HasLiveLocalDecisionWindow()) return;
            GD.PrintErr("[ArenaOl] ⚠ 检测到「本地模态」标志残留（无任何存活的决策窗口）→ 已自愈复位（用户实测偶发双击无反应）");
            _activationSelectionBusy = false;
        }

        /// <summary>附属卡双击激活：有多个可激活效果则弹联机效果列表供选择，再按所选发动；单效果直接发动（与单机一致）。</summary>
        private void OnAttachmentDoubleClicked(CardUI cardUI)
        {
            // 【测试观测·GUI 注入】只计数，不改行为（双击激活链路是否被触达的确定性证据）。
            _attachDoubleClickCountForTest++;
            // 【2026-09 防御加固】先自愈可能残留的"本地模态"标志（偶发双击无反应的兜底）
            HealStaleLocalModalFlag();
            HealStaleLocalModalFlag();
            if (_activationSelectionBusy || _noticeWindowOpen) { GD.Print($"[ArenaOl] ⏸ 交互被本地模态吞掉（busy={_activationSelectionBusy} notice={_noticeWindowOpen}）→ 已提示并自愈检查"); return; }   // 本地模态：防重复双击/提示窗期间
            if (cardUI?.Instance == null || _matchClient == null)
            {
                GD.Print("[ArenaOl] 双击激活忽略：卡实例或联机客户端未就绪");
                return;
            }
            if (cardUI.Instance.ControllerId != _viewSeat && !HasBothSidesActivateAbility(cardUI.Instance))
            {
                GD.Print($"[ArenaOl] 双击激活忽略：{cardUI.Instance.PlayerTemplate?.CardName} " +
                         $"控制者={cardUI.Instance.ControllerId} ≠ 本方={_viewSeat}");
                return;
            }
            var inst = cardUI.Instance;
            if (inst.CurrentZone == CardZone.AreaZone && TryAdvancePlanByDoubleClick(cardUI, "地区角色")) return;
            // 【2026-09 修复·JC019/JC024（与单机 Arena 同款）】候选＝**模板 ∪ 运行期授予**
            // （`GetAllActivateAbilities`）：JC019 授予宿主的激活能力不在宿主模板里，
            // 旧写法（只读 `EffectDataList`）会判成"无可激活能力"直接忽略双击。
            // 【2026-09 修复·纯客户端】纯客户端拿不到服务端的"运行期授予"表 ⇒ 再并入
            // 服务端投影的能力清单（`GameViewSnap.ActivationAbilities`），否则联机下宿主的
            // 授予能力**既不能拖拽也没有双击菜单**。
            var abilities = CollectOnlineActivateAbilities(inst);
            // 【2026-11-04 修复·JC019 结附后"宿主效果用不了"】**附属自身没有可发动能力时，双击落到宿主**。
            // 附属卡 UI 压在宿主之上（结附关系就是这么画的），双击命中处几乎必然被附属收走；
            // 而 JC019 这类"授予宿主能力"的武器自身**没有**激活能力 ⇒ 旧实现直接判"无可激活能力"忽略，
            // 用户读作"JC019 结附于 JC024 后，JC024 的效果完全用不了"。
            // 口径：附属**自己有**可发动能力 → 用附属自己的；自己没有 → 视为"我要用宿主的能力"。
            if (abilities.Count == 0 && inst.AttachedTo != null
                && inst.AttachedTo.CurrentZone == CardZone.AreaZone)
            {
                GD.Print($"[ArenaOl] 双击命中附属 {inst.PlayerTemplate?.CardName}（自身无可发动能力）→ 转宿主 " +
                         $"{inst.AttachedTo.PlayerTemplate?.CardName}");
                inst = inst.AttachedTo;
                if (inst.ControllerId != _viewSeat && !HasBothSidesActivateAbility(inst))
                {
                    GD.Print($"[ArenaOl] 双击激活忽略：宿主控制者={inst.ControllerId} ≠ 本方={_viewSeat}");
                    return;
                }
                abilities = CollectOnlineActivateAbilities(inst);
            }
            if (abilities.Count == 0)
            {
                GD.Print($"[ArenaOl] {inst.PlayerTemplate?.CardName} 无可激活能力，忽略双击");
                return;
            }
            // 【2026-09 用户口径·JC053】"**不能直接发激活，要打开面板后展示一项可选、一项置灰**"：
            // 只有 1 条能力时**也不得盲目直发**——若该条当前不可用（前置不满足/已横置/无合法目标），
            // 必须开面板把它**置灰**展示（否则就是"有高亮、点了没反应"，用户实测）。可用且仅 1 条时仍直发（省一次点击）。
            // 【2026-10 用户口径·JC093】**次数上限全部用尽**（如"每回合至多发动两次"已用两次）⇒
            // 双击**不开面板、无反馈**（用户："使用两次效果后双击不需要反馈"）。
            if (ActivateEligibility.AllAbilitiesUsesExhausted(inst, abilities, _viewSeat))
            {
                GD.Print($"[ArenaOl] ⏹ 双击忽略：{inst.PlayerTemplate?.CardName} 的激活能力本回合次数已全部用尽");
                return;
            }
            if (abilities.Count == 1 && !IsActivationEffectDisabled(inst, abilities[0]))
            {
                ChooseActivationAbility(inst, abilities[0]);
                return;
            }
            GD.Print($"[ArenaOl] 打开激活面板：{inst.PlayerTemplate?.CardName} 能力 {abilities.Count} 条（含置灰项）");
            ShowOnlineEffectChoice(inst, abilities);
        }

        /// <summary>
        /// 【2026-11-04】**选中一条激活能力后的唯一出口**（双击直发 / 效果选择列表 / 后续新入口都必须走这里）。
        ///
        /// 为什么要分流：`SendActivation` 上行时 `targetUid` 为空，而服务端
        /// `GodotIntentRouter.ActivateAbility` 对"需要选卡目标"的能力会**直接抛错**
        /// （`激活 {effectId} 需要指定目标（targetUid 为空）` ⇒ 客户端提示窗"效果需要目标"），
        /// 于是"从效果列表里选 JC019 的那条"＝点了就报错、永远拿不到选目标窗（用户实测）。
        /// 正确链路：需卡目标 ⇒ 进 **CAT1/CAT2 取目标**（`BeginActivationTargetSelection`），选完再带 `targetUid` 上行。
        ///
        /// 🔴 **只动"需不需要取目标"这一层，不动"用哪种窗"那一层**：本方法只按目标形态分流"直接上行 / 先取目标"，
        /// 真正的呈现仍由 `BeginActivationTargetSelection` 内部的 `CardPickChannel.Decide` → `PresentPick` 决定
        /// （候选全 cat-1 ⇒ 场上高亮＋提示窗；含任一 cat-2（墓地/资产/结附于卡的附属/封印）⇒ 卡面网格窗）。
        /// 因此**墓地/资产类（CAT2）效果的表现不变**，不得在这里另写一套 if 把它们导向场上点选。
        /// </summary>
        private void ChooseActivationAbility(CardInstance inst, EffectData ability)
        {
            _activationSelectionBusy = false;
            if (inst == null || ability == null || _matchClient == null) return;
            // 手牌行动同拖放：由服务端按效果顺序下发目标/代价选择，避免本地先问一次。
            if (inst.CurrentZone == CardZone.Hand && ability.Scope == ZoneScope.HandZone)
            {
                SendActivation(inst, ability);
                return;
            }
            var spec = ability.Target;
            if (spec?.Optional == true && TargetZonePool.IsZonePileSpec(spec))
            {
                // 由服务端收集墓地等牌堆的可选目标，空池直接发动，有候选也能跳过。
                SendActivation(inst, ability);
                return;
            }
            bool needsCardTarget = spec != null && spec.NeedsSelection
                && spec.Kind != TargetKind.Area
                && !PlayerTargetPool.IsPlayerSpec(spec);
            if (needsCardTarget)
            {
                GD.Print($"[ArenaOl] 激活取目标：{inst.PlayerTemplate?.CardName} 能力={ability.EffectId} → 进选目标流程");
                BeginActivationTargetSelection(inst, ability);
                return;
            }
            SendActivation(inst, ability);
        }

        /// <summary>
        /// 【2026-10 用户口径·JC085】**墓地行动（联机）**：墓地中声明 `PlayerCardData.PlayableFromGraveyard`
        /// 的卡双击 → **先弹技能/激活选择窗**（只有一条也弹，与单机同款）→ 选该项后再弹**选择地区窗** →
        /// 上行 `PlayCard{targetAreaUid}`，由**服务端**权威校验费用/忠诚/阶段/来源区（客户端不重算规则）。
        /// 门禁＝`TurnManager.CanPlayFromGraveyardNow`（同一实现，喂快照投影态）。
        /// </summary>
        private void OnGraveyardPlayRequested(CardUI cardUI)
        {
            HealStaleLocalModalFlag();
            if (_activationSelectionBusy || _noticeWindowOpen)
            {
                GD.Print($"[ArenaOl] ⏸ 墓地行动被本地模态吞掉（busy={_activationSelectionBusy} notice={_noticeWindowOpen}）");
                return;
            }
            var inst = cardUI?.Instance;
            if (inst == null || _matchClient == null) return;
            var tmpl = inst.PlayerTemplate;
            if (tmpl == null || !IsGraveyardPlaySource(inst))
            {
                GD.Print($"[ArenaOl] 墓地行动忽略：{tmpl?.CardName} 未声明『墓地行动』也未获得打出许可");
                return;
            }
            if (!inst.CurrentZone.IsGraveyardLike())
            {
                GD.Print($"[ArenaOl] 墓地行动忽略：{tmpl.CardName} 当前不在墓地（{inst.CurrentZone}）");
                return;
            }
            if (inst.ControllerId != _viewSeat)
            {
                GD.Print($"[ArenaOl] 墓地行动忽略：{tmpl.CardName} 控制者={inst.ControllerId} ≠ 本方={_viewSeat}");
                return;
            }
            var clientTurn = _matchClient.ClientTurnManager;
            bool viewAuthorized = ClientLegalityView?.GraveyardPlayUids?.Contains(inst.UID) == true;
            if (clientTurn != null && !clientTurn.CanPlayFromGraveyardNow(inst, out string why, viewAuthorized))
            {
                GD.PrintErr($"[ArenaOl] 墓地行动忽略：{tmpl.CardName} → {why}");
                RefreshActivateHighlights();
                return;
            }

            // 第一级：**技能/激活选择窗**（与单机同款；即使只有一条也弹）
            var actionItems = new List<ActivationChoiceItem>
            {
                new ActivationChoiceItem
                {
                    Label = $"墓地行动：从墓地正面打出「{tmpl.CardName}」",
                    OnChosen = () => OpenOnlineGraveyardAreaChoice(inst),
                },
            };
            _activationSelectionBusy = true;
            OpenOnlineChoiceWindow(actionItems, () => { _activationSelectionBusy = false; });
            GD.Print($"[ArenaOl] 墓地行动：{tmpl.CardName} 双击 → 弹技能选择窗（1 条）");
        }

        /// <summary>
        /// 【2026-10·JC085·联机】墓地行动第二级：**场上高亮地区 + 点击**（对齐单机 `OpenGraveyardAreaChoice` 的
        /// `RequestActivateTargetSelection(isArea: true)`），选中地区后上行 `PlayCard{targetAreaUid}`。
        /// 【2026-10-19 用户口径】不再弹「地区1/地区2/地区3」文字按钮窗——应选择场上高亮地区。
        /// </summary>
        private void OpenOnlineGraveyardAreaChoice(CardInstance inst)
        {
            if (inst == null || _matchClient == null) return;
            var tmpl = inst.PlayerTemplate;
            // 【2026-10-19 修复·JC085】地区列表必须取 `ClientAreaManager.GetOrderedAreaUids()`——
            // 与单机 `OpenGraveyardAreaChoice` 同源。旧写法 `ClientZoneManager.GetZoneCards(AreaZone, 0)`
            // 在联机快照投影下拿不到地区卡（地区卡注册在 `AreaManager._areas`，不在 ZoneManager 的
            // `_area` 桶），于是 `areas.Count == 0` ⇒ 直接 return，第二级选地区永远弹不出来。
            var areas = _matchClient.ClientAreaManager?.GetOrderedAreaUids() ?? new List<string>();
            if (areas.Count == 0)
            {
                GD.PrintErr($"[ArenaOl] 墓地行动：快照里没有可放置的地区（{tmpl?.CardName}）");
                _activationSelectionBusy = false;
                return;
            }
            GD.Print($"[ArenaOl] 墓地行动：进入选地区（高亮 {areas.Count} 个地区，{tmpl?.CardName}）");

            // 场上高亮地区 + 点击（地区点击经 AreaSlot.OnAreaClicked → OnAreaTargetPicked → 上行 PlayCard）
            _pendingGraveyardPlayUid = inst.UID;
            _activationSelectionBusy = true;
            _activationTargetActive = true;
            _activationTargetSource = null;       // 本路径不是"激活/出牌"，地区点击走 OnAreaTargetPicked
            _activationTargetAbility = null;
            _pendingPlayCardUid = null;
            _pendingChoiceTargetRequest = null;   // 非服务端下发，不回到 ChoiceResult
            _activationLegalCardUids.Clear();
            _activationLegalAreaUids.Clear();
            foreach (var u in areas) _activationLegalAreaUids.Add(u);
            ApplyOnlineAreaHighlights();

            EnsureTargetWindow();
            if (_onlineTargetWindow == null)
            {
                GD.PrintErr("[ArenaOl] 墓地行动：目标提示窗不可用 → 回退文字按钮");
                ClearActivationTargetSelection();
                _activationSelectionBusy = false;
                return;
            }
            // 【2026-10-19 修复·JC085 无法确认】地区点击必须接到 `OnTargetPicked`：
            // `ArenaOl._Input` 的"场上点击高亮选目标"分支（`_activationTargetActive`）**先于**
            // `AreaSlot._GuiInput` 执行，点地区会走 `PickLegalActivationAreaAt` → `_onlineTargetWindow.PickFromArena(hit)`
            // → `OnTargetPicked`。旧写法把这里置 null ⇒ 点地区后 `PickFromArena` 空投递，什么都不发生
            // （用户实测："选择地区后无法点确认，确认框消失了"）。现接到统一入口 `OnAreaTargetPicked`（墓地行动上行 PlayCard）。
            _onlineTargetWindow.OnTargetPicked = OnAreaTargetPicked;
            _onlineTargetWindow.SetBlocking(false);
            _onlineTargetWindow.Open(tmpl?.CardName ?? "墓地行动", "请点击场上高亮的地区完成打出。", extraLabel: "取消（不打出）");
            _onlineTargetWindow.OnExtra = () =>
            {
                GD.Print($"[ArenaOl] 墓地行动：选地区被取消（不上行 PlayCard）：{tmpl?.CardName}");
                ClearActivationTargetSelection();
            };
        }

        /// <summary>秘社双击激活：有多个激活选项则弹联机选项列表供选择，再按所选发动。
        /// 与单机 Arena.OnCouncilDoubleClicked 一致：每个选项取首个 EffectData。</summary>
        private void OnCouncilDoubleClicked(CouncilCardUI cardUI)
        {
            HealStaleLocalModalFlag();
            if (_activationSelectionBusy || _noticeWindowOpen) { GD.Print($"[ArenaOl] ⏸ 交互被本地模态吞掉（busy={_activationSelectionBusy} notice={_noticeWindowOpen}）→ 已提示并自愈检查"); return; }
            if (cardUI?.Instance == null || _matchClient == null) return;
            if (cardUI.Instance.ControllerId != _viewSeat) return;
            var inst = cardUI.Instance;
            var councilTmpl = inst.CouncilTemplate;
            if (councilTmpl == null || councilTmpl.ActivationOptions == null || councilTmpl.ActivationOptions.Count == 0)
            {
                GD.Print($"[ArenaOl] 秘社 {councilTmpl?.CardName} 无激活选项，忽略双击");
                return;
            }
            var options = new List<(Script.Data.Cards.CouncilActivationOption opt, List<EffectData> effs)>();
            foreach (var opt in councilTmpl.ActivationOptions)
            {
                if (opt?.EffectDataList == null || opt.EffectDataList.Count == 0) continue;
                var effs = new List<EffectData>();
                foreach (var e in opt.EffectDataList) if (e != null) effs.Add(e);
                if (effs.Count == 0) continue;
                options.Add((opt, effs));
            }
            if (options.Count == 0)
            {
                GD.Print($"[ArenaOl] 秘社 {councilTmpl.CardName} 无有效激活选项，忽略双击");
                return;
            }
            // 【2026-11-01 用户口径·貘组②"UI 上出现了两个"】选项与效果**不是一对一**：
            // 卡文写"获得**或**失去""选择一项"时，数据 = **一个选项 + 多条 EffectData**。
            // 因此总数只有 1 条时直接发动，否则先出一级窗（一个**选项**一项），
            // 选中后若该选项含多条效果再出二级窗（一条**效果**一项）。
            int totalEffects = 0;
            foreach (var (_, effs) in options) totalEffects += effs.Count;
            if (totalEffects == 1)
            {
                foreach (var (_, effs) in options) { SendActivation(inst, effs[0]); return; }
            }

            _activationSelectionBusy = true;
            var items = new List<ActivationChoiceItem>();
            for (int i = 0; i < options.Count; i++)
            {
                var (opt, effs) = options[i];
                // 组内置灰判定：**全部**效果都不可发动才置灰（部分可发动时点进去在二级窗里精确区分）。
                bool allDisabled = true;
                foreach (var e0 in effs) if (!IsActivationEffectDisabled(inst, e0)) { allDisabled = false; break; }
                bool disabled = allDisabled;
                string optName = string.IsNullOrEmpty(opt.OptionName)
                    ? GetActivationAbilityLabel(effs[0])
                    : opt.OptionName;
                string label = (i + 1) + ". " + optName;
                if (disabled) label += EffectDisabledReason(inst, effs[0]);
                else if (effs.Count > 1) label += "（点开后二选一）";
                var capturedEffs = effs;
                var capturedOpt = opt;
                items.Add(new ActivationChoiceItem
                {
                    Label = label,
                    Disabled = disabled,
                    OnChosen = () =>
                    {
                        if (capturedEffs.Count == 1)
                        {
                            _activationSelectionBusy = false;
                            SendActivation(inst, capturedEffs[0]);
                            return;
                        }
                        // 多效果：保持 `_activationSelectionBusy`（二级窗自己会再置 true），
                        // 由 `OpenOnlineChoiceWindow` 统一接管模态与取消路径。
                        ShowCouncilOptionSubChoice(inst, capturedOpt, capturedEffs);
                    }
                });
            }
            OpenOnlineChoiceWindow(items);
        }

        /// <summary>
        /// 【2026-11-01】秘社"一个选项含多条效果"的**二级窗**（卡文"获得**或**失去""选择一项"）。
        ///
        /// 文案来源优先级：`CouncilActivationOption.ChildLabels[i]` → `EffectData.FaqNote` → `EffectId`。
        /// 每条效果**单独**置灰（服务端投影逐条判 `Activatable`），所以会出现"一条可点、一条灰"——
        /// 这正是用户要的"不满足前置的那条灰掉"，而不是整个按钮灰。
        /// </summary>
        private void ShowCouncilOptionSubChoice(CardInstance inst, Script.Data.Cards.CouncilActivationOption opt,
            List<EffectData> effs)
        {
            _activationSelectionBusy = true;
            var items = new List<ActivationChoiceItem>();
            for (int i = 0; i < effs.Count; i++)
            {
                var eff = effs[i];
                string name = null;
                if (opt?.ChildLabels != null && i < opt.ChildLabels.Count) name = opt.ChildLabels[i];
                if (string.IsNullOrEmpty(name)) name = GetActivationAbilityLabel(eff);
                bool disabled = IsActivationEffectDisabled(inst, eff);
                string label = (i + 1) + ". " + name;
                if (disabled) label += EffectDisabledReason(inst, eff);
                EffectData captured = eff;
                items.Add(new ActivationChoiceItem
                {
                    Label = label,
                    Disabled = disabled,
                    // 【2026-11-04】不再直接 `SendActivation`（`targetUid` 为空会被服务端判"需要指定目标"而报错，
                    // 用户实测"选 JC019 那条直接提示效果需要目标、不弹选目标窗"）：统一走
                    // `ChooseActivationAbility`——需卡目标的能力进 CAT1/CAT2 选目标流程，其余原样上行。
                    OnChosen = () => ChooseActivationAbility(inst, captured)
                });
            }
            OpenOnlineChoiceWindow(items);
        }

        /// <summary>为附属/角色卡的多个可激活效果构建联机效果列表并弹出。</summary>
        private void ShowOnlineEffectChoice(CardInstance inst, List<EffectData> abilities)
        {
            _activationSelectionBusy = true;
            var items = new List<ActivationChoiceItem>();
            for (int i = 0; i < abilities.Count; i++)
            {
                var eff = abilities[i];
                bool disabled = IsActivationEffectDisabled(inst, eff);
                string label = (i + 1) + ". " + GetActivationAbilityLabel(eff);
                if (disabled) label += EffectDisabledReason(inst, eff);
                EffectData captured = eff;
                items.Add(new ActivationChoiceItem
                {
                    Label = label,
                    Disabled = disabled,
                    // 【2026-11-04】不再直接 `SendActivation`（`targetUid` 为空会被服务端判"需要指定目标"而报错，
                    // 用户实测"选 JC019 那条直接提示效果需要目标、不弹选目标窗"）：统一走
                    // `ChooseActivationAbility`——需卡目标的能力进 CAT1/CAT2 选目标流程，其余原样上行。
                    OnChosen = () => ChooseActivationAbility(inst, captured)
                });
            }
            OpenOnlineChoiceWindow(items);
        }

        /// <summary>实例化联机效果选择窗口并弹出（点窗外不关闭；取消回调复位本地选择态）。
        /// `onCancelled` 非空时用调用方回调（如"激活代价窗"需要在取消时**回包 Cancelled**，否则服务端要等到超时）。</summary>
        private void OpenOnlineChoiceWindow(List<ActivationChoiceItem> items, System.Action onCancelled = null)
        {
            if (_onlineChoiceWindow != null && GodotObject.IsInstanceValid(_onlineChoiceWindow))
            {
                // 【2026-10-19】旧窗必须**先 Hide() 再 QueueFree()**：QueueFree 是帧末延迟释放，
                // 只靠它会与新窗共存一个 popup 帧，新窗在 Godot 的 popup 秩序里被压掉（JC085 实测：
                // "点了墓地行动没有任何反应"）。与 `OnlineActivationChoiceWindow.ChooseAndClose` 同口径。
                PopupTransition.Close(_onlineChoiceWindow, free: true);
            }
            _onlineChoiceWindow = new OnlineActivationChoiceWindow();
            AddChild(_onlineChoiceWindow);
            _onlineChoiceWindow.OnCancelled = onCancelled ?? (() => { _activationSelectionBusy = false; });
            _onlineChoiceWindow.Init(items);
            WindowCenter.PopupCentered(_onlineChoiceWindow);
            // 焦点异步抢回：旧窗刚 Hide 掉，同帧抢焦点可能被引擎的焦点恢复逻辑盖回去
            Callable.From(() => { if (GodotObject.IsInstanceValid(_onlineChoiceWindow)) _onlineChoiceWindow.GrabFocus(); }).CallDeferred();
            _activationSelectionBusy = true;   // 决策期间本地模态（并延后快照应用，避免重建打断窗口）
        }

        /// <summary>
        /// 【2026-11-16·XQ022】该卡上是否有「**双方玩家都能够发动此能力**」的激活能力
        /// （`EffectData.ActivatableByBothSides` / 条件式 `BothSidesPrereq`，判定唯一实现＝
        /// `ActivateEligibility.IsBothSidesActivatable`）。
        ///
        /// 为什么客户端需要它：双击激活的**第一道门禁**是"只能点自己的卡"
        /// （用户实测日志 `双击激活忽略：州议员贝伦·希恩斯 控制者=1 ≠ 本方=2`）。
        /// 卡文明确"双方都能够发动"时必须放行，否则对手**看不到也点不动**这条能力；
        /// 真正的资格/费用/时机仍由服务端 `ActivateEligibility` + `EffectEngine.ActivateAbility` 权威判定，
        /// 客户端只负责"别把合法的点按挡在本地"。
        /// </summary>
        private static bool HasBothSidesActivateAbility(CardInstance inst)
        {
            if (inst == null) return false;
            foreach (var e in ActivateEligibility.GetAllActivateAbilities(inst))
            {
                if (e == null) continue;
                if (e.Timing is not (EffectTiming.AttachmentActivated or EffectTiming.CharacterActivated)) continue;
                if (ActivateEligibility.IsBothSidesActivatable(e)) return true;
            }
            return false;
        }

        /// <summary>
        /// 【2026-09】某场上卡的"可激活能力"候选（联机）：**本地（模板 ∪ 本地可见的运行期授予）**
        /// ∪ **服务端投影**（`GameViewSnap.ActivationAbilities` 里本地看不到的条目，如 JC019 授予宿主的能力）。
        /// 投影条目用**代理 `EffectData`** 表达：只带 EffectId / 展示名 / 目标形态（真实限制与候选
        /// 一律取自服务端投影，见 `ComputeLegalCardTargetUids` 的投影优先分支）。
        /// </summary>
        private List<EffectData> CollectOnlineActivateAbilities(CardInstance inst)
        {
            var result = new List<EffectData>();
            if (inst == null) return result;
            foreach (var e in ActivateEligibility.GetAllActivateAbilities(inst))
                if (e != null && e.Timing is EffectTiming.AttachmentActivated or EffectTiming.CharacterActivated)
                    result.Add(e);

            var view = ClientLegalityView;
            if (view?.ActivationAbilities == null) return result;
            foreach (var a in view.ActivationAbilities)
            {
                if (a == null || a.SourceUid != inst.UID) continue;
                bool exists = false;
                foreach (var e in result)
                    if (e != null && e.EffectId == a.EffectId) { exists = true; break; }
                if (exists) continue;
                result.Add(new EffectData
                {
                    EffectId = a.EffectId,
                    Timing = EffectTiming.CharacterActivated,
                    FaqNote = a.Label ?? "",
                    Target = new TargetSpec
                    {
                        Kind = (TargetKind)a.TargetKindValue,
                        NeedsSelection = a.NeedsSelection,
                    },
                });
            }
            return result;
        }

        /// <summary>
        /// 单条激活效果在列表中的简短描述。
        /// 【2026-11】优先级补入 `EffectData.CardText`（该效果的精确卡文小段，作者在 `Build` 里填）：
        /// 旧实现 FaqNote → EffectId，未写 FaqNote 的卡在"选哪条能力发动"窗口里只剩内部编号
        /// （`JC024_2_…`），玩家看不出区别。缺省（未填 CardText）时行为与旧实现逐字一致。
        /// </summary>
        private static string GetActivationAbilityLabel(EffectData ability)
        {
            if (!string.IsNullOrEmpty(ability.CardText)) return ability.CardText;
            if (!string.IsNullOrEmpty(ability.FaqNote)) return ability.FaqNote;
            if (!string.IsNullOrEmpty(ability.EffectId)) return ability.EffectId;
            return "激活效果";
        }

        /// <summary>联机本地粗筛：某激活效果当前是否置灰不可发动（次数用尽 / 需横置但已横置 / 需目标但无合法目标）。</summary>
        private bool IsActivationEffectDisabled(CardInstance inst, EffectData e)
        {
            // 【2026-11-01 收敛】**首选服务端权威结论**：投影逐条下发 `Activatable`
            // （＝`ActivateEligibility.CanActivateEffect`，与 `CanActivate` / 候选枚举同一实现）。
            // 旧实现在客户端另拼一套粗判（次数/横置/本地目标候选），漏掉牌作代价候选、封印手牌候选、
            // 目标地区候选、费用、行动窗口…用户实测因此出现"按钮灰"（服务端其实可以）与
            // "能点却被服务端拒"（服务端其实不行）两种相反的错误。
            var legalityView = ClientLegalityView;
            if (legalityView?.ActivationAbilities != null && !string.IsNullOrEmpty(e?.EffectId))
            {
                bool cardHasProjection = false, found = false, activatable = true, cardActivatable = false;
                foreach (var a in legalityView.ActivationAbilities)
                {
                    if (a == null || a.SourceUid != inst.UID) continue;
                    cardHasProjection = true;
                    if (a.EffectId == e.EffectId) { found = true; activatable = a.Activatable; }
                }
                if (cardHasProjection)
                {
                    foreach (var uid in legalityView.ActivatableUids)
                        if (string.Equals(uid, inst.UID, System.StringComparison.Ordinal)) { cardActivatable = true; break; }
                    // 整卡不可发动 ⇒ 每条都灰（服务端 `CanActivate` 的结论）
                    if (!cardActivatable) return true;
                    // 有投影但缺这一条 ⇒ 服务端判该条不可发动
                    return !found || !activatable;
                }
                // 这张卡完全不在投影范围内（如手牌行动 JC110）⇒ 退回下面的本地粗判，不当成"全灰"。
            }
            // 局部粗判（无投影时的兜底；纯客户端无 `EffectEngine.Instance`，只能判这几条）。
            // 【2026-10·JC093】次数上限用尽（每回合/每局）⇒ 置灰（计数随快照下发，客户端可本地判定；
            // 与单机 `Arena` 的置灰文案同源：`ActivateEligibility.IsAbilityUsesExhausted`）。
            if (Script.Manager.ActivateEligibility.IsAbilityUsesExhausted(inst, e, _viewSeat)) return true;
            // 【2026-09 修复·JC053】结算条件（前置）不满足 → 置灰。与候选侧 `ActivateEligibility.CanActivate`
            // 的 `ConditionAllowsActivation` 同源（单一实现）。
            if (!Script.Manager.ActivateEligibility.ConditionAllowsActivation(e, inst)) return true;
            bool needsTap = !string.IsNullOrEmpty(e.ActivateCondition) && e.ActivateCondition.Contains("横置本角色");
            if (needsTap && inst.IsTapped) return true;
            if (e.Target != null && e.Target.NeedsSelection)
            {
                // 【P2·联机】地区目标 / 玩家目标：候选由**服务端**下发（地区槽位高亮 / 独立选人窗），
                // 客户端本地不判"有无合法目标"（判定权威在服务端，避免两套口径）。
                if (e.Target.Kind == TargetKind.Area) return false;
                if (Script.Manager.PlayerTargetPool.IsPlayerSpec(e.Target)) return false;
                if (!e.Target.Optional && ComputeLegalCardTargetUids(inst, e).Count == 0) return true;
            }
            return false;
        }

        /// <summary>置灰原因后缀（与单机 OpenAttachmentActivateChoice 文案一致）。</summary>
        private string EffectDisabledReason(CardInstance inst, EffectData e)
        {
            // 【2026-11-01】**优先用服务端给出的真实原因**（`CheckActivateEffect` 在判定处产出的短句）。
            // 旧实现只覆盖"次数/前置/已横置"三条，其余一律落到"（无合法目标）"——于是
            // "费用不足""不在你的行动步骤""牌作代价不足"全被伪装成"无合法目标"，
            // 用户只能反复报"场上有合法目标却显示无合法目标"。原因只有判定方知道，UI 不许猜。
            var legalityView = ClientLegalityView;
            if (legalityView?.ActivationAbilities != null && !string.IsNullOrEmpty(e?.EffectId))
            {
                foreach (var a in legalityView.ActivationAbilities)
                {
                    if (a == null || a.SourceUid != inst.UID || a.EffectId != e.EffectId) continue;
                    if (!string.IsNullOrEmpty(a.BlockReason)) return "（" + a.BlockReason + "）";
                    break;
                }
            }
            // 【2026-10·JC093】次数上限用尽（与单机置灰文案一致）
            if (Script.Manager.ActivateEligibility.IsAbilityUsesExhausted(inst, e, _viewSeat)) return "（本回合次数已用尽）";
            // 【2026-09 修复·JC053】前置条件不满足的原因文案（与单机一致）
            if (!Script.Manager.ActivateEligibility.ConditionAllowsActivation(e, inst)) return "（前置条件不满足）";
            bool needsTap = !string.IsNullOrEmpty(e.ActivateCondition) && e.ActivateCondition.Contains("横置本角色");
            if (needsTap && inst.IsTapped) return "（已横置，无法横置自身）";
            return "（当前不可发动）";
        }

        /// <summary>统一激活上行入口：**选择类入参（目标地区 / 卡目标 / 代价 / 玩家目标）全部由服务端接管逐项询问**
        /// （与单机那几套窗 1:1）。客户端只上行"我要发动这条能力"，不再自己先选一次目标。
        ///
        /// 【2026-11-01·批次五】旧实现对"需卡目标"的激活在**客户端本地**先走场上点选
        /// （`BeginActivationTargetSelection`），带来三个偏差：
        ///  ① 呈现不分 cat-1/cat-2 ⇒ 目标在墓地/资产的能力（颂亡者②/梦魇族群②）弹出一个
        ///     "请点场上高亮的卡"的窗，而场上没有可点的卡；
        ///  ② 顺序与卡文相反（卡文"选择目标地区，令…墓地中的目标角色牌"＝先地区后卡）；
        ///  ③ 与"选择类入参由服务端接管"的既有口径分叉，两套实现会各自漂移。
        /// 现在统一交服务端：`ActivateAbilityWithChoicesAsync` 按卡文顺序逐项下发 `ChoiceRequest`，
        /// 客户端一律按 `CardPickChannel.Decide` 分流（cat-1 ⇒ 场上高亮点选，cat-2 ⇒ 卡面选择窗）。</summary>
        private void SendActivation(CardInstance inst, EffectData ability, string targetUid = "")
        {
            if (inst == null || ability == null || _matchClient == null) return;
            string name = inst.PlayerTemplate?.CardName ?? inst.CouncilTemplate?.CardName ?? "卡";
            _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.ActivateAbility, inst.UID, ability.EffectId, targetUid ?? "");
            GD.Print($"[ArenaOl] 上行 ActivateAbility: {name} effect={ability.EffectId} target={targetUid}");
        }

        // ==================== 出牌拖拽：合法目标高亮（对齐单机 UpdateDragTargetHighlights） ====================

        private CardUI _handDragHighlightSource;
        private readonly List<CardUI> _handDragHighlighted = new List<CardUI>();

        /// <summary>
        /// 拖拽手牌期间高亮合法目标（对齐单机 `CardDragController.UpdateDragTargetHighlights`）：
        /// 仅在"无蒙版"时生效；合法目标**优先取服务端下发的合法性投影**（`GameViewSnap.PlayTargets`），
        /// 无投影时退回调用与服务端同一份规则函数（`CardManager.IsLegalPlayTarget`）本地求值。
        /// 每帧调用（拖拽是移动过程，无事件可依）。
        /// </summary>
        private void UpdateHandDragTargetHighlights()
        {
            if (_maskMode != MaskMode.None || _activationSelectionBusy || _noticeWindowOpen)
            {
                ClearHandDragTargetHighlights();
                return;
            }

            // 找到"本地玩家正在拖拽的手牌卡"
            CardUI dragging = null;
            var localHand = HandCtr(_viewSeat);   // 视角归一：本方手牌恒在下方
            if (localHand != null)
            {
                foreach (var kv in _cardUIMap)
                {
                    var ui = kv.Value;
                    if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                    if (!ui.IsDragging) continue;
                    if (ui.GetParent() != localHand) continue;
                    dragging = ui;
                    break;
                }
            }
            if (dragging?.Instance == null)
            {
                ClearHandDragTargetHighlights();
                return;
            }
            if (!ReferenceEquals(_handDragHighlightSource, dragging))
            {
                ClearHandDragTargetHighlights();
                if (dragging.Instance.PlayerTemplate is { } template && CardManager.RequiresCardTarget(template))
                    PulseEnemyShields(_viewSeat);
            }
            _handDragHighlightSource = dragging;

            var cardMgr = _matchClient?.ClientCardManager;
            if (cardMgr == null) return;

            // 【2026-10 用户口径·JC110】手牌中的"手牌行动"卡：拖拽期间的**合法落点**是"该激活能力的目标"
            // （不是打出目标）⇒ 高亮按激活目标算（服务端投影优先，`ComputeLegalCardTargetUids`），
            // 否则玩家看不到"可以放在哪个角色上"。只手牌行动卡走这条，不影响其余手牌（返回，不做秘社高亮）。
            var dragHandAbility = ActivateEligibility.GetHandScopedActivateAbility(dragging.Instance);
            if (dragHandAbility != null && ActivateEligibility.IsDraggableAbility(dragHandAbility))
            {
                var legalTargets = ComputeLegalCardTargetUids(dragging.Instance, dragHandAbility);
                foreach (var kv in _cardUIMap)
                {
                    var ui = kv.Value;
                    if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                    if (ReferenceEquals(ui, dragging)) continue;
                    bool legal = legalTargets.Contains(ui.Instance.UID);
                    bool was = _handDragHighlighted.Contains(ui);
                    if (legal && !was) { ui.SetTargetHighlight(true); _handDragHighlighted.Add(ui); }
                    else if (!legal && was) { ui.SetTargetHighlight(false); _handDragHighlighted.Remove(ui); }
                }
                return;
            }

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (ReferenceEquals(ui, dragging)) continue;
                if (ui.Instance.IsHidden) continue;
                // 高亮范围与落点命中范围一致：争夺区/附属区/**资产区**（对齐单机 UpdateDragTargetHighlights；
                // 资产区为 2026-10·JC107"消灭目标附属或资产"补齐，落点命中同样含资产）。
                var zone = ui.Instance.CurrentZone;
                if (zone != CardZone.AreaZone && zone != CardZone.AttachedZone && zone != CardZone.AssetZone) continue;
                bool legal = IsLegalPlayTargetForClient(dragging.Instance, ui.Instance);
                bool was = _handDragHighlighted.Contains(ui);
                if (legal && !was) { ui.SetTargetHighlight(true); _handDragHighlighted.Add(ui); }
                else if (!legal && was) { ui.SetTargetHighlight(false); _handDragHighlighted.Remove(ui); }
            }

            // 本方秘社为合法目标时高亮（对齐单机 SetCouncilHighlight）
            var ownCouncilUi = CouncilCtr(_viewSeat) != null
                ? FindOwnCouncilUi()
                : null;
            if (ownCouncilUi?.Instance != null)
                ownCouncilUi.SetTargetHighlight(IsLegalPlayTargetForClient(dragging.Instance, ownCouncilUi.Instance));
        }

        private void BeginHandTargetArrow(CardUI card)
        {
            _historyDragSource = card;
            _handTargetPointer = card.GetVisualGlobalRect().GetCenter();
            if (_handTargetArrow == null) return;
            _handTargetArrow.SetBendSeat(_actingSeat);
            _handTargetArrow.SetColor(StackArrowColor.ColorOfSeat(_actingSeat));
            UpdateHandTargetArrow();
        }

        private void UpdateHandTargetArrow()
        {
            if (_handTargetArrow == null) return;
            if (!GodotObject.IsInstanceValid(_historyDragSource) || !_historyDragSource.IsDragging
                || !_historyDragSource.IsVisibleInTree() || !_historyDragSource.UsesHandTargetArrow)
            {
                _handTargetArrow.Visible = false;
                return;
            }

            Rect2 cardRect = _historyDragSource.GetVisualGlobalRect();
            if (cardRect.HasPoint(_handTargetPointer))
            {
                _handTargetArrow.Visible = false;
                return;
            }

            _handTargetArrow.SetPoints(StackArrow.EdgeToward(cardRect, _handTargetPointer), _handTargetPointer);
            _handTargetArrow.Visible = true;
        }

        /// <summary>清除拖拽期间的合法目标高亮。</summary>
        private void ClearHandDragTargetHighlights()
        {
            foreach (var ui in _handDragHighlighted)
                if (ui != null && GodotObject.IsInstanceValid(ui)) ui.SetTargetHighlight(false);
            _handDragHighlighted.Clear();
            _handDragHighlightSource = null;
            var ownCouncilUi = FindOwnCouncilUi();
            if (ownCouncilUi != null && GodotObject.IsInstanceValid(ownCouncilUi)) ownCouncilUi.SetTargetHighlight(false);
        }

        /// <summary>取本方秘社卡 UI（秘社 UI 不在 _cardUIMap 中）。</summary>
        private CouncilCardUI FindOwnCouncilUi()
        {
            foreach (var kv in _councilCardUIMap)
            {
                var ui = kv.Value;
                if (ui?.Instance == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (ui.Instance.ControllerId == _viewSeat) return ui;
            }
            return null;
        }

        /// <summary>计算某激活效果在客户端投影中的合法卡目标 UID 集合（卡目标；地区目标暂缓）。
        /// 【P2·单一判定】优先读服务端投影（`GameViewSnap.AbilityTargets`：服务端用
        /// `ActivateEligibility.IsLegalActivateTarget` 逐个候选算出）；无该条目时退回调用同一份规则函数
        /// 本地求值（输入已在 P0/P1 补齐：本局 PlayerManager + 静止标记 + 运行时授予均随快照到位）。</summary>
        private HashSet<string> ComputeLegalCardTargetUids(CardInstance source, EffectData ability)
        {
            var legal = new HashSet<string>();
            if (source == null || ability?.Target == null || !ability.Target.NeedsSelection) return legal;
            if (ability.Target.Kind == TargetKind.Area) return legal;

            var view = ClientLegalityView;
            if (view?.AbilityTargets != null)
            {
                var proj = view.AbilityTargets.Find(x => x != null && x.SourceUid == source.UID
                                                         && x.EffectId == ability.EffectId);
                if (proj != null)
                {
                    foreach (var u in proj.TargetUids) legal.Add(u);
                    return legal;
                }
            }

            var zone = _matchClient?.ClientZoneManager;
            var cardMgr = _matchClient?.ClientCardManager;
            var playerMgr = _matchClient?.ClientPlayerManager;
            if (zone == null || cardMgr == null) return legal;
            // 【2026-11-01】候选池与服务端投影保持一致：**非争夺区**目标（附属/秘社/墓地/手牌/资产/封印）
            // 走 `TargetZonePool`（大类 + `TargetSpec.Filter` + Restrictions 一次判完）。
            // 旧实现无条件只扫 `CardZone.AreaZone` ⇒ "目标角色**或附属**"（计时者①）与
            // "你墓地中的目标…"（梦魇族群②/颂亡者②）在**没有投影**时恒为 0 候选，
            // 于是这些能力被置灰并显示"无合法目标"——正是用户报的那几条。
            if (Script.Manager.TargetZonePool.IsZonePileSpec(ability.Target))
            {
                // 【2026-11-01·批次五】用 `CollectUnified`（非争夺区 ∪ 争夺区角色/暗藏者）：
                // "目标角色**或附属**"这类混合声明的角色那一半在争夺区，`Collect` 不枚举它
                // ⇒ 旧实现给玩家的候选漏掉全部角色（计时者①）。
                foreach (var c in Script.Manager.TargetZonePool.CollectUnified(ability.Target, source.ControllerId,
                             cardMgr, zone, playerMgr, source.ZoneDetailId, source))
                    if (c != null) legal.Add(c.UID);
                return legal;
            }
            var cards = zone.GetZoneCards(CardZone.AreaZone, 0);
            if (cards == null) return legal;
            foreach (var c in cards)
            {
                if (c == null) continue;
                // 【2026-10 用户口径·JC108】声明"目标含自身"（`Target.CanTargetSelf`）的能力，
                // **来源卡本身也是合法目标**（与服务端 `IsLegalActivateTarget` / 候选枚举同一口径）；
                // 此前无条件跳过自身 ⇒ 客户端"选不到自己"，拖回自身被判取消。
                if (c == source && ability.Target.CanTargetSelf != true) continue;
                if (ability.Target.IsLocalZone && c.ZoneDetailId != source.ZoneDetailId) continue;
                if (ActivateEligibility.IsLegalActivateTarget(source, ability, c, cardMgr, playerMgr)) legal.Add(c.UID);
            }
            return legal;
        }

        /// <summary>进入"场上点击高亮"选目标：计算合法目标、高亮对应卡 UI、打开复用提示窗。</summary>
        private void BeginActivationTargetSelection(CardInstance source, EffectData ability)
        {
            PulseEnemyShields(_actingSeat);
            var legal = ComputeLegalCardTargetUids(source, ability);
            if (legal.Count == 0)
            {
                if (ability.Target?.Optional == true)
                {
                    SendActivation(source, ability);
                    return;
                }
                GD.Print($"[ArenaOl] {source.PlayerTemplate?.CardName ?? source.CouncilTemplate?.CardName} 激活效果无合法目标，忽略：{ability.EffectId}");
                _activationSelectionBusy = false;
                return;
            }

            // 【2026-11-01·批次五·窗口规范】**激活取目标也必须按 cat-1 / cat-2 分流**。
            //
            // 旧实现无条件走"场上高亮 + 提示窗"（＝cat-1 那一套），于是**目标在墓地/资产/封印区**的能力
            // （MSJC016 颂亡者②、MSJC017 梦魇族群②）会弹出一个"请点击场上高亮的卡"的窗，
            // 而场上根本没有可点的卡 ⇒ 玩家卡在一个点不动的窗上。规范（《选卡找卡UI优化方案》3.1/3.3）：
            //  · 候选**全部** cat-1（争夺区角色/暗藏者、结附·封印于地区、自己手牌、秘社、地区）⇒ 提示窗 + 场上点选；
            //  · 候选**含任意** cat-2（墓地、资产、结附于卡的附属、封印于卡…）⇒ 整单走**卡面网格选择窗**。
            // 判定与呈现都只走唯一入口（`Decide` → `PresentPick`），本处不再自己 if。
            var pickMgrAct = _matchClient?.ClientCardManager;
            var actCands = new List<CardInstance>();
            foreach (var u in legal)
            {
                var inst = pickMgrAct?.GetInstance(u);
                if (inst != null) actCands.Add(inst);
            }
            var actKind = CardPickChannel.Decide(actCands, _viewSeat, multiSelect: false);
            if (actKind != PickPresentation.FieldSingle)
            {
                string srcName = source.PlayerTemplate?.CardName ?? source.CouncilTemplate?.CardName ?? "激活效果";
                var capturedSrc = source;
                var capturedAb = ability;
                _activationSelectionBusy = true;
                var gridCall = new PickCall
                {
                    Title = $"{srcName}：请选择目标牌",
                    Hint = "候选里有场上点不到的牌（墓地/资产/结附于卡的附属等），请在本窗中选择",
                    ChooserId = _viewSeat,
                    Cards = actCands,
                    CardUids = new List<string>(legal),
                    AllowCancel = true,
                    CancelLabel = "取消（不发动）",
                    OnSinglePicked = uid =>
                    {
                        _activationSelectionBusy = false;
                        ClearActivationTargetSelection();
                        if (string.IsNullOrEmpty(uid) || _matchClient == null) return;
                        _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.ActivateAbility,
                            capturedSrc.UID, capturedAb.EffectId, uid);
                        GD.Print($"[ArenaOl] 上行 ActivateAbility(选择窗+目标): {srcName} effect={capturedAb.EffectId} target={uid}");
                    },
                    OnCancelled = () =>
                    {
                        GD.Print($"[ArenaOl] 激活取目标被取消（选择窗，不上行意图）：{srcName}");
                        _activationSelectionBusy = false;
                        ClearActivationTargetSelection();
                    },
                };
                if (PresentPick(actKind, gridCall)) return;
                _activationSelectionBusy = false;
                GD.PrintErr($"[ArenaOl] 激活取目标呈现失败（{actKind}）⇒ 退回场上点选：{ability.EffectId}");
            }

            _activationSelectionBusy = true;
            _activationTargetActive = true;
            _activationTargetSource = source;
            _activationTargetAbility = ability;
            _activationLegalCardUids.Clear();
            foreach (var u in legal) _activationLegalCardUids.Add(u);

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (_activationLegalCardUids.Contains(ui.Instance.UID)) ui.SetTargetHighlight(true);
            }

            EnsureTargetWindow();
            if (_onlineTargetWindow != null)
            {
                // 【2026-10 用户口径·JC108/JC110】取目标**必须弹提示框且支持取消**；
                // 取消 ⇒ 不上行任何意图（不付费、不入堆叠，卡留在原处），只清掉高亮与本地状态。
                _onlineTargetWindow.OnTargetPicked = OnActivationTargetPicked;
                _onlineTargetWindow.SetBlocking(false);   // 点击穿透到场上卡
                _onlineTargetWindow.Open(source.PlayerTemplate?.CardName ?? "激活效果",
                    "请点击场上高亮的合法目标卡完成选择。",
                    extraLabel: "取消（不发动）");
                _onlineTargetWindow.OnExtra = () =>
                {
                    GD.Print($"[ArenaOl] 激活取目标被取消（不上行意图、不付费、不入堆叠）：" +
                             $"{source.PlayerTemplate?.CardName}");
                    ClearActivationTargetSelection();
                };
            }
        }

        // ==================== 【2026-10-29·收敛执行器】选卡呈现唯一出口 ====================

        /// <summary>
        /// 最近一次呈现实际用到的形态（`-1` ⇒ 还没走过）。
        /// 给测试直接用：**判"分派对不对"不必再数源码字符串**（原来只数 `ClassifyUids` 出现次数，
        /// "调了却把结果丢掉、照样开通用窗"也能全绿）。
        /// </summary>
        public PickPresentation LastPickPresentation { get; private set; } = (PickPresentation)(-1);

        /// <summary>
        /// 【测试注入口·生产不调用】把"最近一次呈现形态"复位成未走过。
        ///
        /// 为什么需要：`LastPickPresentation` 是**只写不复位**的观测值，而 `StartRig` 的开局调度
        /// 自己就会走一次 `PresentPick(FieldMultiConfirm)`。用例若不先复位，"等呈现"的条件当场成立，
        /// 断言读到的是**上一条请求（调度）的残留**——于是判据变成"看上一次是什么"，
        /// 既可能假绿（残留恰好等于期望）也可能假红（残留是别的），与本次请求毫无关系。
        /// </summary>
        internal void ResetPickPresentationForTest() => LastPickPresentation = (PickPresentation)(-1);

        /// <summary>
        /// 【测试观测口·生产不调用】还有几条决策请求排在"待呈现"队列里（已从网关取走、尚未开窗）。
        ///
        /// 为什么需要：`Gateway.PendingCount` 只反映"服务端还没拿到回包"，请求一旦被
        /// `EnqueueChoiceRequest` 收进本队列，计数就归零 —— 于是"等开局调度收尾"的循环会提前判定
        /// "没有待答请求"退出，而那条请求会在下一次切视角时忽然弹窗（把后续用例的前提搅乱）。
        /// </summary>
        internal int AwaitingChoicePresentationCountForTest => _choicesAwaitingPresentation.Count;

        /// <summary>呈现成功累计次数（诊断用）。</summary>
        public int PresentPickOkCount { get; private set; }

        /// <summary>呈现失败累计次数——失败**不等于 bug**，等于"这个形态没画出来，交回调用方兜底"。</summary>
        public int PresentPickFailCount { get; private set; }

        /// <summary>
        /// 【唯一呈现出口】按 <paramref name="kind"/> 分派到对应实现。
        ///
        /// 约定：调用方**只许**把 `CardPickChannel.Decide(...)` 的返回值原样传进来，
        /// 不许自己再 if（"分类对了但 UI 没跟上"就是这么来的——1 个判定函数被 6 个消费点各自二次判断）。
        /// 返回 false ＝该形态没画出来，调用方走自己的兜底（通用面板 / 卡面网格 / 不上行）。
        /// </summary>
        private bool PresentPick(PickPresentation kind, PickCall call)
        {
            if (call == null) return false;

            bool ok;
            switch (kind)
            {
                case PickPresentation.FieldSingle:       ok = PresentFieldSingle(call); break;
                case PickPresentation.FieldMultiConfirm: ok = PresentFieldMultiConfirm(call); break;
                case PickPresentation.CardGridWindow:    ok = PresentCardGridWindow(call); break;
                case PickPresentation.HiddenListWindow:  ok = PresentHiddenListWindow(call); break;
                default:                                 ok = false; break;
            }

            if (ok) { LastPickPresentation = kind; PresentPickOkCount++; }
            else PresentPickFailCount++;

            GD.Print($"[ArenaOl·选卡呈现] {kind} ⇒ {(ok ? "已呈现" : "未呈现（交回调用方兜底）")}"
                + $"｜「{call.Title}」候选卡 {call.Cards.Count} 张、地区 {(call.AreaUids?.Count ?? 0)} 个");
            return ok;
        }

        /// <summary>场上高亮 + 点一张即提交（单目标 / 地区槽）。</summary>
        private bool PresentFieldSingle(PickCall call)
        {
            EnsureTargetWindow();
            if (_onlineTargetWindow == null)
            {
                // 装置都不在：把可能已经置位的本地模态复位，否则后续点击全被吞掉
                _activationSelectionBusy = false;
                _activationTargetActive = false;
                _pendingChoiceTargetRequest = null;
                return false;
            }
            if (call.Cards.Count == 0 && (call.AreaUids == null || call.AreaUids.Count == 0)) return false;

            _activationSelectionBusy = true;
            _activationTargetActive = true;
            _activationTargetSource = null;                 // 本形态不是"激活/出牌"，选中后由回调决定回什么
            _activationTargetAbility = null;
            _pendingPlayCardUid = call.PendingPlayCardUid;  // 事务卡路径用；其它路径为 null
            _pendingChoiceTargetRequest = call.ChoiceRequest;

            _activationLegalCardUids.Clear();
            foreach (var c in call.Cards)
                if (c != null && !string.IsNullOrEmpty(c.UID)) _activationLegalCardUids.Add(c.UID);
            _activationLegalAreaUids.Clear();
            if (call.AreaUids != null)
                foreach (var u in call.AreaUids)
                    if (!string.IsNullOrEmpty(u)) _activationLegalAreaUids.Add(u);

            // 【2026-11-30·WM017 人工测试 #5】**先把上一次/上一槽的目标高亮全部复位**：
            // 旧实现只对"本槽合法集"点 true，上一次选过的卡会继续亮着 —— 逐槽流程开到第 2 窗时，
            // 第 1 窗选中的那张（以及其它已失效候选）仍然是高亮态，玩家以为它还能点，点了却毫无反应。
            foreach (var kv0 in _cardUIMap)
            {
                var ui0 = kv0.Value;
                if (ui0 == null || !GodotObject.IsInstanceValid(ui0)) continue;
                ui0.SetTargetHighlight(false);
            }
            foreach (var kv0 in _councilCardUIMap)
            {
                var ui0 = kv0.Value;
                if (ui0 == null || !GodotObject.IsInstanceValid(ui0)) continue;
                ui0.SetTargetHighlight(false);
            }

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (_activationLegalCardUids.Contains(ui.Instance.UID)) ui.SetTargetHighlight(true);
            }
            // 秘社不在 `_cardUIMap`（走 `_councilCardUIMap`）但同样可能是合法目标
            // （JC051「结附于本方秘社」的宿主候选）⇒ 必须一并高亮，否则玩家"看不到可点目标"。
            HighlightOnlineCouncilTargets(true);
            ApplyOnlineAreaHighlights();

            _onlineTargetWindow.OnTargetPicked = call.OnSinglePicked ?? OnServerChoiceTargetPicked;
            _onlineTargetWindow.OnExtra = call.OnExtra;
            // 【JZ021·2026-11-28】`AllowCancel` / `CancelLabel` / `OnCancelled` 必须**继续往下传**：
            // 旧实现只传标题/提示/`ExtraLabel`，"独立取消出口"在 `FieldSingle` 形态下被整个丢掉 ——
            // 窗上只剩"（点场上卡后自动关闭）"，玩家点不到卡就完全退不出来
            // （实测：JZ021 牺牲代价只有一个场上候选时，取消键不存在，服务端一直等回包 ⇒ 本地模态卡死）。
            // `ExtraLabel` 那条路（确认按钮当出口）行为不变；只在**真有回调**时才开取消出口，
            // `OnCancelled` 为空的调用方维持旧观感（否则会出现"点了没反应"的取消键）。
            _onlineTargetWindow.OnCancelled = call.OnCancelled ?? _onlineTargetWindow.OnCancelled;
            bool allowCancelExit = call.AllowCancel && call.OnCancelled != null;
            _onlineTargetWindow.SetBlocking(false);          // 点击穿透到场上卡/地区

            // 提示按"这一槽要干什么"给：只有地区候选时才说"点高亮地区"，否则说"点场上卡"。
            string hint = call.Hint;
            if (string.IsNullOrEmpty(hint))
                hint = call.Cards.Count == 0 && (call.AreaUids?.Count ?? 0) > 0
                    ? "请点击一个高亮的地区。"
                    : "请在场上选择合法目标卡（点击场上卡或秘社完成选择）。";

            _onlineTargetWindow.Open(string.IsNullOrEmpty(call.Title) ? "请选择目标" : call.Title,
                hint, call.ExtraLabel, allowCancelExit, call.CancelLabel);
            return true;
        }

        /// <summary>
        /// 场上高亮 + 多选 + 提示窗确认。
        /// 两个子形态靠**候选自身**区分（不用调用方声明，声明就又会各说各话）：
        /// 候选全是"本机自己的手牌"⇒ 手牌多选状态机；否则 ⇒ 场上多选（`FieldMultiPick`）。
        /// </summary>
        private bool PresentFieldMultiConfirm(PickCall call)
        {
            if (call.TimeMarkerLimits != null) return BeginFieldTimeMarkers(call);
            bool fromHand = call.Cards.Count > 0;
            foreach (var c in call.Cards)
                if (c == null || c.CurrentZone != CardZone.Hand || c.OwnerId != call.ChooserId)
                { fromHand = false; break; }

            if (fromHand)
            {
                var cards = new List<CardInstance>();
                foreach (var c in call.Cards)
                    if (c != null && !string.IsNullOrEmpty(c.UID)) cards.Add(c);
                if (cards.Count == 0) return false;

                int minCount = Mathf.Max(0, call.MinCount);
                int maxCount = call.MaxCount > 0 ? Mathf.Min(call.MaxCount, cards.Count) : cards.Count;
                return BeginHandPick(cards, minCount, maxCount,
                    hint: string.IsNullOrEmpty(call.Hint) ? "左键选择，右键取消选择" : call.Hint,
                    titlePrefix: string.IsNullOrEmpty(call.Title) ? "已选择" : call.Title,
                    confirmLabel: call.ConfirmLabel,
                    cancelLabel: call.CancelLabel,
                    allowCancel: call.AllowCancel,
                    onConfirm: uids => call.OnMultiConfirmed?.Invoke(uids),
                    forMulligan: call.IsMulligan,
                    windowTitle: call.WindowTitle,
                    onCancel: call.OnCancelled);
            }

            // 场上多选：既有实现读的是服务端请求里的一次性聚合字段（`MultiMaxCards` 等），无请求则无从呈现
            if (call.ChoiceRequest == null) return false;
            // SelectHandCards 也能携带CAT1场上候选。复用现有执行器时须传递同一数量约束。
            if (call.ChoiceRequest.RequestKind == ChoiceRequest.Kind.SelectHandCards)
            {
                call.ChoiceRequest.MultiMinCards = call.MinCount;
                call.ChoiceRequest.MultiMaxCards = call.MaxCount;
                call.ChoiceRequest.MultiCardLabel = "场上高亮的牌";
            }
            return OpenOnlineFieldMultiPickWindow(call.ChoiceRequest);
        }

        /// <summary>卡面网格窗（候选含 cat-2：资产区 / 结附于卡的附属 / 锁定的封印）。
        /// 【JZ-RF04·2026-11-23】也承担"卡 **或** 地区同窗单选"（`call.AreaUids` 非空时并排给出地区格）。</summary>
        private bool PresentCardGridWindow(PickCall call)
        {
            // 【批4·2026-11-12 用户实测·XQ020】`OnMultiConfirmed` 非空 ⇒ **网格窗多选**形态
            // （候选含 cat-2 时的多目标槽请求；此前这里恒按单选开窗，多选请求只能退回场上点选）。
            if (call != null && call.OnMultiConfirmed != null) return PresentCardGridWindowMulti(call);

            var uids = new List<string>();
            foreach (var c in call.Cards)
                if (c != null && !string.IsNullOrEmpty(c.UID)) uids.Add(c.UID);
            if (uids.Count == 0)
            {
                foreach (var u in call.CardUids)
                    if (!string.IsNullOrEmpty(u)) uids.Add(u);
            }
            var areaTiles = BuildAreaTiles(call.AreaUids);
            if (uids.Count == 0 && areaTiles.Count == 0) return false;

            return TryOpenOnlineCardPickWindow(
                call.Title, uids, call.ChooserId,
                call.Hint, call.AllowCancel, call.CancelLabel,
                onPicked: inst => call.OnSinglePicked?.Invoke(inst?.UID ?? string.Empty),
                onCancelled: () => call.OnCancelled?.Invoke(),
                areas: areaTiles,
                onPickedArea: uid => (call.OnAreaPicked ?? call.OnSinglePicked)?.Invoke(uid));
        }

        /// <summary>
        /// 把地区 UID 列表翻成"窗内地区格"的 (UID, 文案)。文案与场上地区卡一致：`地区 n` + 地区名。
        /// 空/重复 UID 跳过（重复会让同一地区出现两格、且选中态互相打架）。
        /// </summary>
        private List<(string Uid, string Label)> BuildAreaTiles(List<string> areaUids)
        {
            var tiles = new List<(string Uid, string Label)>();
            if (areaUids == null || areaUids.Count == 0) return tiles;
            var areaMgr = _matchClient?.ClientAreaManager;
            var seen = new HashSet<string>();
            foreach (var uid in areaUids)
            {
                if (string.IsNullOrEmpty(uid) || !seen.Add(uid)) continue;
                int idx = AreaIndexInView(uid);
                string name = areaMgr?.GetAreaInstance(uid)?.AreaTemplate?.CardName;
                string label = string.IsNullOrEmpty(name)
                    ? (idx > 0 ? $"地区 {idx}" : "地区")
                    : (idx > 0 ? $"地区 {idx}\n{name}" : name);
                tiles.Add((uid, label));
            }
            return tiles;
        }

        /// <summary>
        /// 无卡面列表窗（候选**全部**没有可读卡面：对手手牌 / 牌库顶隐藏占位）。
        ///
        /// **尚未实现**——如实返回 false 交回调用方兜底，不假装画了个窗。
        /// 现在没有消费点会走到这里（`Decide` 要求"全部无卡面"，而"对手手牌"的选卡入口
        /// 已在前置检查里按座位拒绝）；一旦有卡走进来，`PresentPickFailCount` 会涨、日志会报，
        /// 不会被静默吞掉。
        /// </summary>
        private bool PresentHiddenListWindow(PickCall call)
        {
            GD.PrintErr("[ArenaOl·选卡呈现] HiddenListWindow 尚未实现（候选全部没有可读卡面）"
                + $"⇒ 交回调用方兜底。「{call.Title}」候选卡 {call.Cards.Count} 张、"
                + $"原始 UID {call.CardUids.Count} 个");
            return false;
        }

        /// <summary>懒加载并实例化复用的单机 TargetSelectionWindow 场景（不改其类源码）。</summary>
        private void EnsureTargetWindow()
        {
            if (_onlineTargetWindow != null && GodotObject.IsInstanceValid(_onlineTargetWindow)) return;
            if (_targetWindowScene == null)
                _targetWindowScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/TargetSelectionWindow.tscn");
            if (_targetWindowScene == null)
            {
                GD.PrintErr("[ArenaOl] TargetSelectionWindow.tscn 加载失败");
                return;
            }
            _onlineTargetWindow = _targetWindowScene.Instantiate<TargetSelectionWindow>();
            AddChild(_onlineTargetWindow);
        }

        /// <summary>场上选中合法目标后：清高亮/关提示窗/复位状态；按当前待办动作上行意图。</summary>
        private void OnActivationTargetPicked(string targetUid)
        {
            var src = _activationTargetSource;
            var ab = _activationTargetAbility;
            var playUid = _pendingPlayCardUid;      // 事务卡出牌路径（甲1）
            bool isArea = _activationLegalAreaUids.Contains(targetUid);
            ClearActivationTargetSelection();
            if (string.IsNullOrEmpty(targetUid) || _matchClient == null) return;

            // 路径一：事务卡（需目标出牌）——复刻单机 BeginSorceryTargetSelection 的"选完目标再出牌"
            if (!string.IsNullOrEmpty(playUid))
            {
                if (!isArea && _matchClient.ClientCardManager?.GetInstance(playUid) is { } playCard
                    && AdditionalPlayAreaEffect(playCard.PlayerTemplate) != null)
                {
                    BeginOnlinePlayAreaSelection(playCard, cardTargetUid: targetUid);
                    return;
                }
                _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard, playUid,
                    isArea ? targetUid : "", isArea ? "" : targetUid);
                GD.Print($"[ArenaOl] 上行 PlayCard(事务卡+目标): {playUid} target={targetUid}");
                return;
            }

            // 路径二：激活能力（原有）
            SendActivation(src, ab, targetUid);
        }

        /// <summary>清理场上高亮、关闭提示窗、复位目标选择状态与本地模态锁。</summary>
        private void ClearActivationTargetSelection()
        {
            if (_choosingHandArea != null && GodotObject.IsInstanceValid(_onlineTargetWindow))
                _onlineTargetWindow.OnCancelled = null;
            _choosingHandArea = null;
            ClearFieldTimeMarkers();
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (_activationLegalCardUids.Contains(ui.Instance.UID)) ui.SetTargetHighlight(false);
            }
            HighlightOnlineCouncilTargets(false);   // 秘社高亮同款清理
            if (_onlineTargetWindow != null && GodotObject.IsInstanceValid(_onlineTargetWindow))
            {
                PopupTransition.Close(_onlineTargetWindow);
                _onlineTargetWindow.OnExtra = null;   // 【2026-09·K15】清掉"本槽出口"回调，避免窗口复用时误触发
            }
            ClearOnlineAreaHighlights();
            _activationTargetActive = false;
            _activationTargetAbility = null;
            _activationTargetSource = null;
            _pendingPlayCardUid = null;
            _pendingGraveyardPlayUid = null;
            _pendingLocalPlayAreaCardUid = null;
            _pendingLocalPlayAreaTargetCardUid = null;
            _activationLegalCardUids.Clear();
            _activationLegalAreaUids.Clear();
            _activationSelectionBusy = false;
        }

        // ==================== 事务卡（需目标出牌）场上选目标（对齐单机） ====================

        /// <summary>
        /// 事务卡需选目标时的联机入口（对齐单机 `Arena.BeginSorceryTargetSelection`）：
        /// 单机是"拖出后弹窗选目标"，联机此处复用既有的"场上高亮 + 复用单机 TargetSelectionWindow"基础设施，
        /// 选完目标再上行 PlayCard(cardUid, null, targetUid)；服务端仍做完整校验与结算。
        /// 若场上无合法目标 / 费用不足 → 不发意图（卡留在手牌，视觉上自行归位）。
        /// </summary>
        /// <summary>
        /// 【2026-11-01】"打出需要选**地区**"的本地取目标（JC127 终局「选择目标地区」等）：
        /// 与既有地区目标通道**同一套表现**——`SetHighlight(true)` + `IsTargetSelectable = true` +
        /// `OnAreaClicked`（点击经 `AreaSlot._GuiInput` → `OnAreaTargetPicked` → 上行 `PlayCard`）。
        ///
        /// 为什么必须单开：地区不是"场上卡"，`BeginOnlinePlayCardTargetSelection` 的卡候选枚举永远取不到它，
        /// 旧实现于是走到"无合法目标 ⇒ 什么都不弹"（用户实测："地区没有高亮，点击地区无反馈"）。
        /// </summary>
        private void BeginOnlinePlayAreaSelection(CardInstance card, bool areaConfirmed = false, string cardTargetUid = null)
        {
            if (card == null || _matchClient == null) return;
            // 【2026-11-22】任何"选地区"窗弹出之前先过前置门禁（与拖拽入口同一判据）。
            if (!PassLocalPlayGate(card, out string areaGateReason))
            {
                GD.Print($"[ArenaOl] 打出选地区被前置门禁拒绝：{card.PlayerTemplate?.CardName} → {areaGateReason}");
                ShowNoticeWindow($"不能打出「{card.PlayerTemplate?.CardName}」：{areaGateReason}");
                return;
            }
            var areas = _matchClient.ClientAreaManager?.GetOrderedAreaUids() ?? new List<string>();
            var areaEffect = AdditionalPlayAreaEffect(card.PlayerTemplate)
                ?? card.PlayerTemplate?.EffectDataList?.FirstOrDefault(e => e?.Timing == EffectTiming.OnSorceryCast);
            bool optionalArea = areaEffect?.OptionalPlayAreaTarget == true;
            bool fromSeal = card.CurrentZone == CardZone.SealedZone;
            if (fromSeal && card.ControllerId == _actingSeat
                && card.PlayerTemplate.ExtraCost?.Kind != ExtraCostKind.DynamicDiscount
                && _matchClient.ClientPlayerManager is { } players
                && players.GetAvailableMana(_viewSeat) < Math.Max(0, card.PlayerTemplate.Cost - ComputeClientCostMod(card)))
            {
                ShowNoticeWindow($"不能打出「{card.PlayerTemplate.CardName}」：费用不足");
                return;
            }
            if (!string.IsNullOrEmpty(areaEffect?.PlayAreaSubCategory))
                // 【TK002·2026-11-28】必须与规则侧同解（`AreaManager.AreaHasSubCategory`：先认地区实例的
                // 运行期授予、再读模板）——只读模板时，被「黄昏界域」结附的地区在客户端选不出来
                // （服务端却认为合法），正是"黄昏地区＝地区子类别"被写成"地区上有 TK002"的反面。
                areas = areas.FindAll(u => _matchClient.ClientAreaManager.AreaHasSubCategory(u, areaEffect.PlayAreaSubCategory));
            if (areas.Count == 0)
            {
                if (fromSeal || !string.IsNullOrEmpty(cardTargetUid)) return;
                // 快照还没到（首帧/重建中）：退回裸意图，由服务端按自身状态复检（fail-closed，不乱猜地区）
                _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard, card.UID, "", "");
                GD.Print($"[ArenaOl] 打出选地区：客户端暂无地区快照 → 上行裸意图 {card.PlayerTemplate?.CardName}");
                return;
            }
            if (optionalArea && !areaConfirmed)
            {
                // R23：打出前的意愿，区分“否但继续打出”与取消。
                _activationSelectionBusy = true;
                var match = _matchClient;
                int seat = _actingSeat, version = card.VersionId;
                var prompt = new ChoicePromptPanel();
                _choicePromptPanel = prompt;
                AddChild(prompt);
                var request = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectEffectMode,
                    Prompt = "是否将此牌封印于目标黄昏地区？", ForceChoice = false };
                request.OptionLabels.Add("是"); request.OptionLabels.Add("否（不封印，继续打出）");
                prompt.Init(request, ResolveChoiceLabel, result =>
                {
                    PopupTransition.Close(prompt);
                    _choicePromptPanel = null;
                    _activationSelectionBusy = false;
                    if (_matchClient != match || card.VersionId != version || card.CurrentZone != CardZone.Hand) return;
                    if (result == null || result.Cancelled) { ReturnToHandPreview(card); return; }
                    if (result.SelectedIndices.Count > 0 && result.SelectedIndices[0] == 0)
                        BeginOnlinePlayAreaSelection(card, true, cardTargetUid);
                    else match.SendIntentAs(seat, PlayerIntent.Kind.PlayCard, card.UID, "", cardTargetUid ?? "");
                });
                WindowCenter.PopupCentered(prompt);
                return;
            }
            _pendingChoiceTargetRequest = null;         // 非服务端下发，不回到 ChoiceResult
            _pendingGraveyardPlayUid = null;
            _pendingLocalPlayAreaCardUid = card.UID;
            _pendingLocalPlayAreaTargetCardUid = cardTargetUid;
            _activationLegalAreaUids.Clear();
            foreach (var u in areas) _activationLegalAreaUids.Add(u);
            _activationTargetActive = true;
            _activationTargetSource = card;
            _activationTargetAbility = null;
            _activationSelectionBusy = true;            // 决策期间本地模态（并延后快照应用，避免重建打断高亮）
            ApplyOnlineAreaHighlights();
            EnsureTargetWindow();
            if (_onlineTargetWindow != null)
            {
                _onlineTargetWindow.OnTargetPicked = OnAreaTargetPicked;
                _onlineTargetWindow.OnCancelled = () =>
                {
                    _pendingLocalPlayAreaCardUid = null;
                    ClearActivationTargetSelection();
                    ReturnToHandPreview(card);
                    GD.Print("[ArenaOl] 打出选地区：取消（不发意图，卡留在手牌）");
                };
                _onlineTargetWindow.OnExtra = optionalArea ? () =>
                {
                    _pendingLocalPlayAreaCardUid = null;
                    ClearActivationTargetSelection();
                    _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard, card.UID, "", cardTargetUid ?? "");
                } : null;
                _onlineTargetWindow.SetBlocking(false);   // 点击穿透到地区槽位
                _onlineTargetWindow.Open(card.PlayerTemplate?.CardName ?? "选择地区",
                    optionalArea ? "请点击场上高亮的地区作为封印目标。" : "请点击场上高亮的地区。", extraLabel: optionalArea ? "否（不封印，继续打出）" : null, allowCancel: true, cancelLabel: "取消（不打出）");
            }
            GD.Print($"[ArenaOl] 打出选地区：高亮 {areas.Count} 个地区，等待点击（{card.PlayerTemplate?.CardName}）");
        }

        private void BeginOnlinePlayCardTargetSelection(CardInstance card, bool cardTargetConfirmed = false)
        {
            if (card?.PlayerTemplate == null || _matchClient == null) return;

            // 【2026-11-22】任何"选目标"窗弹出之前先过前置门禁：没有行动权/不在行动步骤时直接提示，
            // 不让玩家先在一堆高亮里选完才被告知不能打（用户报障原文）。
            if (!PassLocalPlayGate(card, out string targetGateReason))
            {
                GD.Print($"[ArenaOl] 打出选目标被前置门禁拒绝：{card.PlayerTemplate.CardName} → {targetGateReason}");
                ShowNoticeWindow($"不能打出「{card.PlayerTemplate.CardName}」：{targetGateReason}");
                return;
            }

            // 费用预检（对齐单机：费用不足不弹窗、直接不发动）；用快照投影的费用修正计算
            int cost = Mathf.Max(0, card.PlayerTemplate.Cost - ComputeClientCostMod(card));
            var playerMgr = _matchClient.ClientPlayerManager;
            if (cost > 0 && playerMgr != null && playerMgr.GetAvailableMana(_viewSeat) < cost)
            {
                GD.Print($"[ArenaOl] 事务卡 {card.PlayerTemplate.CardName} 费用不足（需{cost}），不弹选目标窗");
                return;
            }

            var clientCardMgr = _matchClient.ClientCardManager;
            var zone = _matchClient.ClientZoneManager;
            if (clientCardMgr == null || zone == null) return;

            // 【2026-11-01 修复·JC127 / JC128】**打出目标的三种形态必须在这里先分流**，
            // 否则会一路走到下面的"无合法卡候选 ⇒ 什么都不弹"（用户实测：
            // "JC127 需要选地区时地区没有高亮、点击无反馈"；"JC128 以玩家为目标的效果判定了无合法目标无法使用"）。
            //  ① **只要地区**（`TargetRules` 只声明 Area，如 JC127「选择目标地区」）：
            //     地区不是"场上卡"，不可能出现在卡候选里 ⇒ 走**地区高亮 + 点击**（点完直接上行 PlayCard）。
            //  ② **只要玩家**（效果 `Target=Player`，如 JC128「选择目标敌方玩家」）：
            //     玩家不是场上节点、也点不到 ⇒ 发**裸打出意图**，由服务端在打出时锁定唯一合法玩家
            //     （`PlayerTargetPool`：2 人局敌方唯一）。
            //  ③ 多目标槽位卡（JC133 等）：同样"裸意图"，由服务端逐槽下发
            //     （`MultiTargetSlot` 的墓地/牌库槽会被客户端呈现为**卡面选择窗**，见 `OpenOnlineMultiTargetSlotWindow`）。
            var allowedKinds = card.PlayerTemplate.GetAllowedTargets() ?? new List<TargetKind>();
            bool allowsArea = allowedKinds.Contains(TargetKind.Area);
            bool allowsPlayer = allowedKinds.Contains(TargetKind.Player);
            bool hasCardKind = false;
            foreach (var k in allowedKinds)
                if (k != TargetKind.None && k != TargetKind.Area && k != TargetKind.Player) { hasCardKind = true; break; }
            // 卡与地区共用一个目标位，由同一批候选决定场上点选或网格。
            bool mixedAreaCard = IsMixedCardAreaPlayTarget(card.PlayerTemplate);
            if (IsMultiTargetCard(card))
            {
                _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard, card.UID, "", "");
                GD.Print($"[ArenaOl] 【K15 多目标】上行 PlayCard（无目标，由服务端逐槽取目标）: {card.PlayerTemplate.CardName}");
                return;
            }
            if (allowsArea && !hasCardKind && !mixedAreaCard)
            {
                BeginOnlinePlayAreaSelection(card);
                return;
            }
            if (allowsPlayer && !hasCardKind && !mixedAreaCard)
            {
                _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard, card.UID, "", "");
                GD.Print($"[ArenaOl] 【玩家目标】上行 PlayCard（无目标，由服务端锁定目标玩家）: {card.PlayerTemplate.CardName}");
                return;
            }

            // 【P2·单一判定】候选优先取服务端投影（`GameViewSnap.PlayTargets`：服务端已用
            // `CardManager.IsLegalPlayTarget` 对完整的候选池算过一遍）；
            // 无投影时退回本地按同一规则函数枚举候选（候选池与单机 Arena.BeginSorceryTargetSelection 一致）。
            var legal = new List<string>();
            var projEntry = ClientLegalityView?.PlayTargets?.Find(x => x != null && x.SourceUid == card.UID);
            if (projEntry != null)
            {
                legal.AddRange(projEntry.TargetUids);
            }
            else
            {
                // 候选：争夺区角色 + 附属区附属 + 秘社 + 资产区 + 墓地（覆盖事务卡可能的目标种类，与单机/LegalityProjection 一致）
                var candidates = new List<CardInstance>(zone.GetZoneCards(CardZone.AreaZone, 0));
                candidates.AddRange(zone.GetZoneCards(CardZone.AttachedZone, 0));
                candidates.AddRange(zone.GetZoneCards(CardZone.CouncilZone, 0));
                candidates.AddRange(zone.GetZoneCards(CardZone.AssetZone, 1));
                candidates.AddRange(zone.GetZoneCards(CardZone.AssetZone, 2));
                candidates.AddRange(zone.GetGraveyardCardsForEffect(_viewSeat, 1));
                candidates.AddRange(zone.GetGraveyardCardsForEffect(_viewSeat, 2));
                // 【XQ004·2026-11-11】堆叠区：无投影时的本地兜底也必须含堆叠卡，
                // 否则"堆叠上有卡却判无合法目标"（与 LegalityProjection 同一候选范围）。
                candidates.AddRange(zone.GetZoneCards(CardZone.Stack, 0));

                foreach (var t in candidates)
                {
                    if (t == null || t == card || t.IsHidden) continue;
                    if (clientCardMgr.IsLegalPlayTarget(card, t)) legal.Add(t.UID);
                }
            }
            // 混合目标只剩地区时也要进入选择。
            if (legal.Count == 0 && !mixedAreaCard)
            {
                GD.Print($"[ArenaOl] 事务卡 {card.PlayerTemplate.CardName} 无合法目标，不弹出选择");
                return;
            }

            if (mixedAreaCard)
            {
                if (!OpenOnlinePlayMixedTargetSelection(card, legal))
                    GD.PrintErr($"[ArenaOl] 混合目标呈现失败，卡留在手牌：{card.PlayerTemplate.CardName}");
                return;
            }

            // 【2026-10-29·收敛执行器】形态只算一次，整单交给 `PresentPick`：
            // 候选含任意 cat-2（资产区 / 结附于角色·秘社的附属）⇒ `CardGridWindow`；
            // 全 cat-1 ⇒ `FieldSingle`（场上高亮 + 点击）。
            // JC107「崩塌的时空」是那个原始事故：目标＝所有区域的附属或资产区的卡 ⇒ 候选同时含
            // "结附于地区的附属(cat-1)"与"结附于角色/秘社的附属 + 资产区(cat-2)"；
            // cat-2 被折叠成角标、场上没有可点卡面，只给"高亮 + 提示窗"⇒ 高亮却点不动。
            var candInsts = new List<CardInstance>();
            foreach (var u in legal)
            {
                var inst = clientCardMgr.GetInstance(u);
                if (inst != null) candInsts.Add(inst);
            }
            var kind = CardPickChannel.Decide(candInsts, _viewSeat, multiSelect: false);

            var pickSource = card;
            var call = new PickCall
            {
                Title = pickSource.PlayerTemplate?.CardName ?? "事务卡",
                Hint = "请点击场上高亮的合法目标卡完成选择。",
                ChooserId = _viewSeat,
                Cards = candInsts,
                CardUids = legal,
                AllowCancel = true,
                CancelLabel = "取消（不打出）",
                ExtraLabel = "取消（不打出）",           // 与既有 `Open(..., extraLabel)` 一致
                PendingPlayCardUid = pickSource.UID,     // `FieldSingle` 选中后由 `OnActivationTargetPicked` 上行
                OnExtra = () =>
                {
                    GD.Print($"[ArenaOl] 事务卡取目标被取消（不上行 PlayCard）：{pickSource.PlayerTemplate?.CardName}");
                    ClearActivationTargetSelection();
                    ReturnToHandPreview(pickSource);
                },
            };

            if (kind == PickPresentation.FieldSingle)
            {
                // 场上点选：走既有"选中即上行 PlayCard"的落点回调（它读 `_pendingPlayCardUid`）
                call.OnSinglePicked = OnActivationTargetPicked;
            }
            else
            {
                // 卡面网格窗：不经过 `_pendingPlayCardUid`，回调自己上行
                call.OnSinglePicked = uid =>
                {
                    if (AdditionalPlayAreaEffect(pickSource.PlayerTemplate) != null)
                    {
                        BeginOnlinePlayAreaSelection(pickSource, cardTargetUid: uid);
                        return;
                    }
                    _matchClient?.SendIntentAs(_actingSeat, PlayerIntent.Kind.PlayCard,
                        pickSource.UID, "", uid ?? "");
                    GD.Print($"[ArenaOl] 事务卡选目标（选卡窗）：{pickSource.PlayerTemplate?.CardName} → {uid}");
                };
                call.OnCancelled = () =>
                {
                    GD.Print($"[ArenaOl] 事务卡取目标被取消（选卡窗，不上行）：{pickSource.PlayerTemplate?.CardName}");
                    ReturnToHandPreview(pickSource);
                };
            }

            if (PresentPick(kind, call))
            {
                GD.Print($"[ArenaOl] 事务卡选目标：{pickSource.PlayerTemplate?.CardName} 合法目标={legal.Count}（形态 {kind}）");
                return;
            }
            GD.PrintErr($"[ArenaOl] 事务卡取目标呈现失败（{kind}）⇒ 不弹出选择，卡留在手牌：{pickSource.PlayerTemplate?.CardName}");
        }

        private static bool IsNonAreaCardTarget(TargetKind kind)
            => kind != TargetKind.None && kind != TargetKind.Area
                && kind != TargetKind.Player && kind != TargetKind.Deck;

        private static bool HasCardAndAreaPlayTargets(PlayerCardData tmpl)
        {
            if (tmpl == null || tmpl.TargetRequirement == TargetRequirement.None) return false;
            var kinds = tmpl.GetAllowedTargets();
            bool hasArea = kinds.Contains(TargetKind.Area);
            bool hasCard = kinds.Any(IsNonAreaCardTarget);

            void Include(TargetKind kind)
            {
                hasArea |= kind == TargetKind.Area;
                hasCard |= IsNonAreaCardTarget(kind);
            }

            void IncludeSpec(TargetSpec spec)
            {
                for (; spec != null; spec = spec.SpecAlt)
                {
                    if (!spec.NeedsSelection) continue;
                    Include(spec.Kind);
                    Include(spec.KindAlt);
                }
            }

            if (tmpl.EffectDataList != null)
                foreach (var effect in tmpl.EffectDataList)
                {
                    if (effect?.Timing != EffectTiming.OnSorceryCast) continue;
                    hasArea |= effect.NeedsAreaTarget;
                    if (MultiTargetSlots.IsMultiTarget(effect))
                    {
                        foreach (var slot in effect.TargetSlots) IncludeSpec(slot?.Spec);
                    }
                    else if (effect.HasModes)
                    {
                        for (int i = 0; i < effect.Modes.Count; i++) IncludeSpec(effect.TargetFor(i));
                    }
                    else IncludeSpec(effect.Target);
                }
            return hasArea && hasCard;
        }

        private static EffectData AdditionalPlayAreaEffect(PlayerCardData tmpl)
            => tmpl?.EffectDataList?.FirstOrDefault(e => e?.Timing == EffectTiming.OnSorceryCast
                && e.NeedsAreaTarget && !e.HasModes && !MultiTargetSlots.IsMultiTarget(e)
                && e.Target?.NeedsSelection == true
                && (IsNonAreaCardTarget(e.Target.Kind) || IsNonAreaCardTarget(e.Target.KindAlt)));

        // 单一目标位的卡或地区二选一。独立地区选择和多槽走各自已有的流程。
        private static bool IsMixedCardAreaPlayTarget(PlayerCardData tmpl)
            => HasCardAndAreaPlayTargets(tmpl)
                && AdditionalPlayAreaEffect(tmpl) == null
                && MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast) == null
                && MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast) == null
                && !tmpl.PlayChoice;

        /// <summary>
        /// 混合单选共用同一批合法卡与地区。全可点时一起高亮，含 CAT2 时一起进网格。
        /// </summary>
        private bool OpenOnlinePlayMixedTargetSelection(CardInstance card, List<string> legalCards)
        {
            if (card == null || _matchClient == null) return false;
            var mgr = _matchClient.ClientCardManager;
            var cards = new List<CardInstance>();
            var seen = new HashSet<string>();
            if (legalCards != null)
                foreach (var uid in legalCards)
                {
                    if (string.IsNullOrEmpty(uid) || !seen.Add(uid)) continue;
                    var inst = mgr?.GetInstance(uid);
                    if (inst != null) cards.Add(inst);
                }
            var areaUids = _matchClient.ClientAreaManager?.GetOrderedAreaUids() ?? new List<string>();
            if (cards.Count == 0 && areaUids.Count == 0) return false;

            string cardName = card.PlayerTemplate?.CardName ?? "卡牌";
            var kind = CardPickChannel.Decide(cards, _viewSeat, multiSelect: false,
                hasAreaCandidates: areaUids.Count > 0);
            var call = new PickCall
            {
                Title = cardName,
                Hint = "请选择一个合法角色、附属或地区。",
                ChooserId = _viewSeat,
                Cards = cards,
                AreaUids = areaUids,
                AllowCancel = true,
                CancelLabel = "取消（不打出）",
            };
            if (kind == PickPresentation.FieldSingle)
            {
                call.PendingPlayCardUid = card.UID;
                call.OnSinglePicked = OnActivationTargetPicked;
                call.ExtraLabel = call.CancelLabel;
                call.OnExtra = () => { ClearActivationTargetSelection(); ReturnToHandPreview(card); };
            }
            else
            {
                call.OnCancelled = () => ReturnToHandPreview(card);
                call.OnSinglePicked = uid => _matchClient?.SendIntentAs(_actingSeat,
                    PlayerIntent.Kind.PlayCard, card.UID, "", uid);
                call.OnAreaPicked = uid => _matchClient?.SendIntentAs(_actingSeat,
                    PlayerIntent.Kind.PlayCard, card.UID, uid, "");
            }
            return PresentPick(kind, call);
        }

        // ==================== 角色卡「拖拽箭头激活」（复刻单机 CardDragController 手势） ====================

        /// <summary>每帧：① 泵送快照应用队列（合并/延后 + 差异路由） ② 维护激活拖拽的箭头与合法目标高亮。</summary>
        public override void _Process(double delta)
        {
            ulong frameStartUsec = Time.GetTicksUsec();
            try
            {
                _counterMotion?.Advance((float)delta);
                TickFrame(delta);
                TickGuide(delta);
#if GODOT_WEB
                var local = LocalMatchLauncher.Instance;
                bool inMatch = local?.IsInMatchStage == true;
                bool busy = inMatch && (_uiFades.Count != 0 ||
                    (_flyLayer != null && GodotObject.IsInstanceValid(_flyLayer) && _flyLayer.ActiveCount > 0));
                bool flying = ((inMatch && !busy) || _areaScroll?.Visible == true) && AnyCardFlying();
                if (inMatch) local.SetPresentationBusy(busy || flying);
                UpdateAreaCulling(flying);
                PrepareSpareCard(frameStartUsec);
#endif
            }
            catch (System.Exception e)
            {
                // 🔴 为什么必须在这里兜（2026-11-10 用户报障：Web 版在对手派遣暗藏时整块冻住、倒计时不再刷新）：
                // `_Process` 里任何一个 tick 抛异常，**本帧后面的 tick 全部不执行**，而引擎不会因此停掉
                // `_Process`，下一帧照样从头再抛一次 ⇒ 画面永久冻在旧快照上。
                // 「倒计时跟着停」正是这条链的证据：`TickClockSubscription` 排在
                // `PumpSnapshotQueue` / `TickAutoPass` / `TickMaskGuard` 之后，前面一抛，它永远轮不到。
                //
                // 兜底**只对 Web 生效**：桌面端与无头测试保持原行为（异常照常抛出，绝不掩盖真实缺陷）。
                ReportFrameException(e);
                if (!OS.HasFeature("web")) throw;
            }
            finally
            {
                WatchFrameCost(frameStartUsec);
#if GODOT_WEB
                if (WebPerfParams.SnapshotPerf && Time.GetTicksUsec() - frameStartUsec >= 4000)
                    WebDiagnostics.Mark("ui.tick", $"{Time.GetTicksUsec() - frameStartUsec}");
#endif
#if GODOT_WEB && !UWPRO_WEB_RELEASE
                if (WebPerfParams.FrameAudit) TraceArenaCost(frameStartUsec);
#endif
            }
        }

        private ulong _nextWebPulse;

        [System.Diagnostics.Conditional("GODOT_WEB")]
        private void TraceWebFrame()
        {
            ulong now = Time.GetTicksMsec();
            if (now < _nextWebPulse) return;
            _nextWebPulse = now + 2000;
            var snap = _snapshotQueue.Applied;
            WebDiagnostics.Mark("heartbeat", $"seat={_viewSeat} turn={snap?.TurnCount} phase={snap?.CurrentPhase}"
                + $" priority={snap?.PriorityPlayerId} stack={snap?.Stack?.Count} rxAgeMs={WebDiagnostics.ReceiveAge()}"
                + $" pending={_snapshotQueue.HasPending} deferred={_snapshotQueue.IsDeferred} merged={_snapshotQueue.CoalescedCount}"
                + $" flights={_flyLayer?.ActiveCount ?? 0} predictions={_localPresentations.Count} phaseLock={PhaseInputLocked}"
                + $" queued={_choicesAwaitingPresentation.Count} unanswered={_choiceSeatByRequestId.Count}"
                + $" busy={_activationSelectionBusy} notice={_noticeWindowOpen} target={_activationTargetActive}");
        }

        /// <summary>
        /// 逐帧 tick 本体（原先直接写在 `_Process` 里）。
        /// 拆出来只为让 `_Process` 能包一层"单个 tick 抛异常不连坐整帧"的兜底，
        /// **执行顺序与语义与拆前逐字一致**。
        /// </summary>
        private void TickFrame(double delta)
        {
            if (PhaseInputLocked)
            {
                _phaseBanner.Advance(delta);
                if (!PhaseInputLocked) ReleasePhaseInput();
            }
            // 🔴 **计时续订必须排在第一位**（2026-11-10 用户报障：Web 版整块冻住时"倒计时停止不刷新"）。
            // 这条只做一件事：每 2s 上行一次 `ClockSync` 续订服务端 6s TTL 的倒计时推送，
            // **不读快照、不碰 UI 节点、不依赖任何本地状态**，因此不存在"要等最新投影"的先后要求。
            // 把它放最前面，等于给"倒计时"加了一道保险：后面无论哪一步卡住或抛异常，
            // 计时都不会跟着停 —— 而"倒计时停了"恰恰是玩家最早能察觉、也最容易误判成"服务器挂了"的症状。
            TickClockSubscription(delta);
            TraceWebFrame();

            // 【临时诊断·2026-11-12】`--wp-covert` 窗口内逐 tick 打 TRACE：wasm abort 是进程级中止，
            // 托管 try/catch 与 `[帧内异常]` 都留不下痕迹，只能靠"最后一条打印"定位冻在哪个 tick。
            bool probeTrace = global::WebPerfParams.CovertProbe
                              && Time.GetTicksMsec() < _covertProbeTraceUntilMs;
            if (probeTrace) Script.IO.WebTrace.Mark("T clock");
            TickTaskRegionShift((float)delta);
            TickStackFollow((float)delta);
            TickLocalPlayWait((float)delta);
#if GODOT_WEB
            // Advance existing fades before applying a new scene state. A fade
            // created by this tick starts at time zero even after a long frame.
            TickUiFades((float)delta);
            if (probeTrace) Script.IO.WebTrace.Mark("T fades");
#endif
            TickSnapshotAndChoices(delta);
            if (probeTrace) Script.IO.WebTrace.Mark("T snapshot");
            TickCovertProbe();             // 【诊断·2026-11-12】`--wp-covert` 自动派遣暗藏（默认关）
            if (probeTrace) Script.IO.WebTrace.Mark("T covert");
            TickAutoPass();                // 【2026-11-04】自动让过 / 智能让过（在快照泵之后：判据用最新投影）
            if (probeTrace) Script.IO.WebTrace.Mark("T autopass");
            TickMaskGuard();               // 【2026-11-07】蒙版守卫：行动步骤结束/次数用完/堆叠非空 ⇒ 完整退出
            if (probeTrace) Script.IO.WebTrace.Mark("T maskguard");
            TickBadgeHover();              // 【2026-10-29】角标悬浮判定（每帧几何轮询，取代 mouse_entered）
            TickCouncilHoverProbe();       // 【诊断·2026-11-12】--wp-badgehover：自动摆结附+指示物并 hover 秘社
            if (probeTrace) Script.IO.WebTrace.Mark("T badgehover");
            TickBadgePeek(delta);          // 【P3b】角标展开面板收起（每帧矩形轮询）
            if (probeTrace) Script.IO.WebTrace.Mark("T badgepeek");
            TickPilePeek(delta);           // 【2026-10-19】资产/墓地：悬停弹卡列表
            if (probeTrace) Script.IO.WebTrace.Mark("T pilepeek");
            UpdateStackArrowEndpoints();   // 堆叠箭头每帧跟随（端点实时更新）
            if (probeTrace) Script.IO.WebTrace.Mark("T arrows");
            RefreshHandAction();
            UpdateHandDragTargetHighlights();   // 拖拽手牌期间的合法目标高亮（对齐单机）
            UpdateHandTargetArrow();
            bool toolsBusy = HistoryMustYield();
            _historyDrawer?.SetYielding(toolsBusy);
            if (_settingsButton != null)
                _settingsButton.Disabled = toolsBusy || _choicesAwaitingPresentation.Count > 0;
            _revealToast?.SetHistoryOpen(_historyDrawer?.IsOpen == true);
            if (probeTrace) Script.IO.WebTrace.Mark("T handhint");
#if !GODOT_WEB
            TickUiFades((float)delta);          // 【2026-11-04·M3】堆叠条目退场 / cat-2 折叠淡出
            if (probeTrace) Script.IO.WebTrace.Mark("T fades");
#endif

            // 【临时诊断·待删】`--wp-flip`：每 3 秒自动 F1/F2 对切一次，用于复现
            // 「切视角后所有卡不显示、再推两份快照恢复」。仅与 `UWPRO_UI_PROBE=1` 搭配使用。
            if (FlipProbeEnabled)
            {
                _flipProbeTimer += (float)delta;
                if (_flipProbeTimer >= 3f)
                {
                    _flipProbeTimer = 0f;
                    GD.Print($"[FLIP] 自动切视角 P{_viewSeat} → P{(_viewSeat == 1 ? 2 : 1)}（前置条件：_seatClients 有该座位）");
                    SwitchViewSeat(_viewSeat == 1 ? 2 : 1);
                }
            }

            if (_activateDragSource == null) return;
            // 防御：源卡 UI 若被快照重建销毁，立即取消拖拽（避免引用失效节点）
            if (!GodotObject.IsInstanceValid(_activateDragSource) || _activateDragSource.Instance == null)
            {
                CancelOnlineActivateDrag();
                return;
            }
            UpdateOnlineActivateDrag(GetGlobalMousePosition());
        }

        // ==================== 帧耗时看门狗 + 帧内异常兜底（2026-11-10） ====================

        /// <summary>超过这个耗时（毫秒）记一条"卡顿帧"。250ms ≈ 60fps 下的 15 帧，正常帧远达不到。</summary>
        private const float FrameSpikeMs = 250f;

        /// <summary>卡顿日志最小间隔（毫秒）：一次长卡顿往往连着几十帧，不压会刷屏并进一步拖慢。</summary>
        private const long FrameSpikeLogIntervalMs = 1500;

        private long _lastFrameSpikeLogMs;
        private int _frameSpikeCount;

        /// <summary>
        /// 帧耗时看门狗：**只读**，不参与任何判定、不改任何状态。
        ///
        /// 为什么加它：用户报「Web 版在桌面版派遣暗藏时整块冻住、倒计时停止刷新」，而桌面版同局正常。
        /// 这类"只在浏览器里卡"的问题靠读代码猜不出是哪一段 —— 必须先知道**卡在哪一帧、那一帧在干什么**。
        /// 这条日志把当帧全部可疑量一次打出来（快照积压 / 决策窗是否挂着 / 卡图在途 / 分区重放明细 / 节点数），
        /// 跑一次就能定位到具体子系统，不必再分批试。
        /// </summary>
        private void WatchFrameCost(ulong frameStartUsec)
        {
            float ms = (Time.GetTicksUsec() - frameStartUsec) / 1000f;
            if (ms < FrameSpikeMs) return;

            _frameSpikeCount++;
            long now = (long)Time.GetTicksMsec();
            if (now - _lastFrameSpikeLogMs < FrameSpikeLogIntervalMs) return;
            _lastFrameSpikeLogMs = now;
            WebDiagnostics.Mark("frame.slow.ms", Script.IO.WebSafeText.Int((int)ms));

            int nodes = _cardUIMap.Count + _graveyardCardUIMap.Count
                        + _councilCardUIMap.Count + _areaCardUIMap.Count;

            // 数值一律走 `WebSafeText.Int`：本日志本身可能在 Web 上打，而浮点/负数格式化会走
            // `NumberFormatInfo` ⇒ wasm 上 abort（见 `WebSafeText` 类头）。诊断日志绝不能再制造一次崩溃。
            GD.PrintErr("[卡顿帧] 本帧 " + Script.IO.WebSafeText.Int((int)ms) + "ms（累计 "
                + Script.IO.WebSafeText.Int(_frameSpikeCount) + " 次）"
                + "｜快照 待应用=" + (_snapshotQueue.HasPending ? 1 : 0)
                + " 入队=" + _snapshotQueue.EnqueueCount
                + " 合并=" + _snapshotQueue.CoalescedCount
                + " 冷却=" + _snapshotCooldownFrames
                + " 遏制=" + (_allocRequest != null ? 1 : 0)
                + "｜卡图 在途=" + CardArtStore.PendingCount
                + " 缓存=" + CardArtStore.CachedCount
                + " 走网络=" + (CardArtStore.NeedsNetwork ? 1 : 0)
                + "｜节点=" + nodes
                + " 争夺区=" + CountAllAreaCards()
                + " 堆叠=" + (_stackContainer?.GetChildCount() ?? 0)
                + "｜分区重放=" + (_partTrace.Length > 0 ? _partTrace.ToString() : "无")
                + " 跳过=" + _partSkipped
                + "｜本地模态 拖拽=" + (_activateDragSource != null ? 1 : 0)
                + " 选目标=" + (_activationTargetActive ? 1 : 0)
                + " 选择=" + (_activationSelectionBusy ? 1 : 0)
                + " 提示窗=" + (_noticeWindowOpen ? 1 : 0));
        }

        /// <summary>同一类异常只打一次（`_Process` 每帧都抛，不压会瞬间刷满控制台、把有用的日志挤掉）。</summary>
        private readonly System.Collections.Generic.HashSet<string> _loggedFrameExceptions = new();

        private void ReportFrameException(System.Exception e)
        {
            if (e == null) return;
            string key = e.GetType().Name + "|" + e.Message;
            WebDiagnostics.Mark("frame.error", e.GetType().Name);
            if (!_loggedFrameExceptions.Add(key)) return;

            GD.PrintErr($"[帧内异常] {e.GetType().Name}：{e.Message}\n{e.StackTrace}");
            if (_loggedFrameExceptions.Count == 1)
                GD.PrintErr("[帧内异常] 同类只打首条。🔴 若只在 Web 出现，优先按 `WebSafeText` 红线条目排查："
                    + "ToLower*/无参 StartsWith/EndsWith/OrdinalIgnoreCase/Char.IsDigit/**负数格式化**——"
                    + "后者在 wasm 上会直接 abort，try/catch 也拦不住。");
        }

        /// <summary>
        /// 快照应用时机控制（延迟掩盖基础）：
        ///  - 本地交互/动画进行中 → 延后应用（上限 <see cref="SnapshotMaxDeferSeconds"/>，超时强制应用避免长期不同步）；
        ///  - 应用前用 SnapshotDiff 对比上一份已应用快照 → 差异指令交 <see cref="RouteRenderCommands"/>（表现层事件源）。
        /// </summary>
        /// <summary>
        /// 快照应用**之前**抓一遍"UID → 当前屏幕位置 + 朝向"，供换区平滑移动与翻面当起点。
        /// 只记可见且可动画的卡；排除拖拽中/冻结的卡（它们的位置由玩家或窗口控制，回跳会打架）。
        /// 注意：`ClearAllUI()` 之后旧节点会被 `QueueFree`，所以这里必须存值（不能存节点引用）。
        /// 【2026-11-03·M0】返回类型 `Vector2` → `CardPose`（位置 + 朝向）：位移与翻面共用同一份起点，
        /// 且将来增量渲染只需换本函数的**来源**（节点自带的 `LastPose`），签名与门禁都不用动。
        /// </summary>
        /// <summary>【转变·2026-11-27】节点当前是否倒置（只有 `CardUI` 有这个概念；
        /// 秘社卡 / 地区卡恒 false）。与 `VisualScaleOf` 同款：给"姿态采集"提供统一读法。
        ///
        /// 只用在 `CaptureSnapshotPositions` —— 那张起点表是 `CardMoveAnim.ApplyAll` 的 `from`，
        /// 也是转变动画唯一的跨重建接续来源。账本写入那边的 `CardPose` 只服务"无节点桶的锚点/飞行起点"，
        /// 用途不同，故不扩展（也避免挤动既有源码契约的定位窗口）。</summary>
        private static bool InvertedOf(Control ui) => ui is CardUI c && c.IsInverted;

        private Dictionary<string, CardPose> CaptureSnapshotPositions()
        {
            var map = new Dictionary<string, CardPose>(_cardUIMap.Count + _areaCardUIMap.Count +
                _councilCardUIMap.Count + _graveyardCardUIMap.Count);
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (!ui.IsVisibleInTree() || ui.IsDragging || ui.FreezeSmoothMove) continue;
                map[kv.Key] = new CardPose(ui.GlobalPosition, ui.IsFaceUp, VisualScaleOf(ui), ui.RotationDegrees, InvertedOf(ui));
                // 【2026-11-06·A7 取证】正在飞行的卡：打印捕获到的实位与目标位。
                // 这是"飞行有没有被新快照吃掉"的唯一直接证据 —— 若 实位≈目标位，说明上一份已经飞完；
                // 若 实位仍是起点，说明这一份会把节点销毁重来。
                if (AnimLogEnabled && ui is CardUI cu && cu.MoveZApplied)
                    GD.Print($"[动画][捕获] uid={kv.Key} 飞行中 实位={PosText(ui.GlobalPosition)}"
                        + $" 目标位={PosText(cu.TargetPosition)}"
                        + $" 剩余={Script.IO.WebSafeText.Float(ui.GlobalPosition.DistanceTo(cu.TargetPosition))}");
            }
            foreach (var kv in _councilCardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (!ui.IsVisibleInTree()) continue;
                map[kv.Key] = new CardPose(ui.GlobalPosition, ui.IsFaceUp, VisualScaleOf(ui), ui.RotationDegrees, InvertedOf(ui));
            }
            // 【2026-11-04·M1】墓地卡也参与起点采集 —— 否则"死亡进墓地 / 弃牌进墓地"只能瞬现。
            // 排除条件与主表一致（拖拽中/冻结的卡位置不由排版决定，回跳会打架）。
            foreach (var kv in _graveyardCardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (!ui.IsVisibleInTree() || ui.IsDragging || ui.FreezeSmoothMove) continue;
                map[kv.Key] = new CardPose(ui.GlobalPosition, ui.IsFaceUp, VisualScaleOf(ui), ui.RotationDegrees, InvertedOf(ui));
            }
            // 【2026-11-04·M4】地区卡（槽位内 / 分数区内两边都登记）：赢取、补位、进世界牌堆都要起点。
            foreach (var kv in _areaCardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (!ui.IsVisibleInTree()) continue;
                map[kv.Key] = new CardPose(ui.GlobalPosition, ui.IsFaceUp, VisualScaleOf(ui), ui.RotationDegrees, InvertedOf(ui));
            }
            return map;
        }

        /// <summary>
        /// 【2026-11-06·A1】起点姿态里的"视觉缩放系数"按**所在区域**取值，不读实时 `Scale.X`。
        ///
        /// 为什么要改：实时 `Scale` 被三方共用 —— 悬停放大会把它写成 1.18、翻面压缩会写成 0.0x、
        /// 区域尺寸过渡会写成 0.714。原来直读它，导致**刚悬停过的卡一换区就被当成"从缩略尺寸放大"**
        /// （凭空多播一次尺寸过渡，且从 1.18 缩回 1.0 抖一下）。区域系数是确定值：
        /// 牌堆里的缩略牌 = 0.714，**资产区 = 0.714**（2026-11-20 起，与牌库/墓地同尺寸），其余一律 1。
        /// </summary>
        private static float VisualScaleOf(Control ui)
        {
            for (Node n = ui.GetParent(); n != null; n = n.GetParent())
                if (n is DeckZone || n is WorldDeckZone) return CardZoneScaleAnim.DeckThumbScale;
            // 【2026-11-20】其余卡读自己的**区域静止缩放**（资产区 0.714，战场/手牌 1）。
            // 仍不读实时 `Scale`：那个值会被悬停/翻面/过渡写花，账本要的是"它在这一区静止时的尺寸"。
            return ui is CardUI c ? c.RestVisualScale : 1f;
        }

        /// <summary>
        /// 【2026-11-06·A3】把**本份快照排版后的姿态**写进账本（键＝`StableId`），供下一份快照规划迁移。
        ///
        /// 必须排在 `ArrangeAll()` + `SyncSmoothTargets()` **之后**、`ApplyAll`/`ApplyArea` **之前**：
        ///  · 之前 —— 节点还没摆好，`GlobalPosition` 是陈旧值；
        ///  · 之后 —— `ApplyAll` 会把节点 `GlobalPosition` 拉回起点，这时读到的是"飞行起点"而不是"终点"，
        ///    下一份快照再从那儿起飞就会越飞越偏。
        ///
        /// 三类"没有卡节点"的桶必须显式给锚点姿态，否则账本里它们就没有坐标，
        /// 下一份快照里这些卡的任何迁移都只能瞬现（这正是历次"抽牌不飞 / 出堆叠凭空冒出来"的根）。
        ///  · 牌库（含地区牌堆）→ 牌堆面板中心 + 缩略系数 0.714 + 背面；
        ///  · 堆叠 → 堆叠面板中心 + 正面；
        ///  · cat-2（折叠成宿主角标的卡）→ 宿主位置 + 背面。
        ///
        /// 写入后按"本份还存在的 StableId"剪枝：卡被放逐/移出对局后条目必须消失，
        /// 否则它回到场上时会从一张早就不存在的位置起飞。
        /// </summary>
        private readonly HashSet<int> _ledgerAlive = new();
        private struct LedgerAnchors
        {
            internal Vector2? World, First, Second, Stack;
        }

        private void WriteLedger(GameSnapshot snap)
        {
            if (snap == null) return;

            _lastAnchorMisses = 0;   // 【B3】与本份快照对齐
            var alive = _ledgerAlive;
            alive.Clear();
            // Geometry is stable only for this pass. Resize and view changes must
            // resolve fresh anchors even when the zone contents are unchanged.
            var anchors = new LedgerAnchors();
            if (snap.Zones != null)
                foreach (var r in snap.Zones) WriteLedgerEntry(r, CardPool.Player, alive, ref anchors);
            if (snap.AreaCards != null)
                foreach (var r in snap.AreaCards) WriteLedgerEntry(r, CardPool.Area, alive, ref anchors);
            if (snap.WorldDeckCards != null)
                foreach (var r in snap.WorldDeckCards) WriteLedgerEntry(r, CardPool.Area, alive, ref anchors);

            _ledger.Prune(alive);
        }

        // A retained row can still be sliding from the hand. Its current position
        // is the animation origin, not the destination recorded in the ledger.
        private static Vector2 LayoutOrigin(Control node)
        {
            if (node is CardUI card && card.RestCenterLocal is Vector2 center &&
                card.RestOwner is Control owner && IsInstanceValid(owner) && card.GetParent() == owner)
            {
                float angle = float.IsNaN(card.RestRotationDeg) ? card.RotationDegrees : card.RestRotationDeg;
                return CardLayoutHelper.RestGlobalOrigin(card, owner, center, angle);
            }
            return node is CouncilCardUI council ? council.LayoutOrigin() : node.GlobalPosition;
        }

        // WriteLedger immediately follows SyncSmoothTargets. Only reuse positions
        // actually synchronized in this pass, including for cards hosting attachments.
        private readonly Dictionary<CardUI, Vector2> _syncedOrigins = new();
        private Vector2 LedgerOrigin(Control node) =>
            node is CardUI card && _syncedOrigins.TryGetValue(card, out var position)
                ? position : LayoutOrigin(node);

        private void WriteLedgerEntry(ZoneCardRef r, CardPool pool, HashSet<int> alive, ref LedgerAnchors anchors)
        {
            if (r == null || r.StableId <= 0) return;
            alive.Add(r.StableId);

            int seat = CardZoneSeat.Of(r);
            int layoutSeat = CardZoneSeat.ForLayout(r);
            string host = CardTransitionPlanner.HostOf(r);
            var zone = r.Zone;

            CardPose pose;
            bool hasPose = true;

            // 【2026-11-06·C1】**cat-2（结附/封印于卡）的账本姿态必须是宿主位置，不是节点当前位置。**
            //
            // 这条分支以前排在"有可见节点"之后，于是踩了一个必然的坑：折叠过渡（`CollapseToHostBadge`）
            // 刻意把节点**留在起飞点**、靠 `TargetPosition` 慢慢吸附到角标（B3 修正），
            // 而 `WriteLedger` 恰好在吸附开始之前那一刻读 `GlobalPosition` ⇒ 账本把"手牌位"记成了
            // 这张卡的上一帧姿态。之后它任何一次换区/展开都会从手牌起飞 —— 用户实测：
            // 「卡a 从手牌结附到卡b，卡b 进入地区2，动画表现是从手牌进入地区」。
            //
            // 账本回答的是"这张卡上一帧**在哪儿**"（＝眼睛最后看到它结束的地方），
            // 折叠途中的那个坐标只是起飞点，不属于"它现在在哪儿"。所以 cat-2 一律记宿主位。
            if (!string.IsNullOrEmpty(host)
                && FindUiByKey(host) is Control hostOfCard
                && GodotObject.IsInstanceValid(hostOfCard) && hostOfCard.IsVisibleInTree())
            {
                pose = new CardPose(LedgerOrigin(hostOfCard), false);
            }
            else if (FindUiByKey(r.Uid) is Control node && GodotObject.IsInstanceValid(node) && node.IsVisibleInTree())
            {
                // 有可见节点：直接读排版后的静止位（`SyncSmoothTargets` 刚跑完，此处就是终点）
                pose = new CardPose(LedgerOrigin(node), FaceUpOf(node), VisualScaleOf(node));
            }
            else if (zone == CardZone.Deck)
            {
                if (pool == CardPool.Area)
                {
                    // 地区牌堆：锚点按**牌堆卡背的真实尺寸**（140×100）算，且带缩略系数
                    // 【2026-11-06·B4】原实现按地区卡真身 196×140 算 ⇒ 左上角恒定偏 (-28,-20)。
                    var p = anchors.World ??= FlyAnchorFor(_worldDeckZone,
                        new Vector2(CardLayoutHelper.WORLD_DECK_CARD_WIDTH, CardLayoutHelper.WORLD_DECK_CARD_HEIGHT));
                    pose = new CardPose(p, false, CardZoneScaleAnim.WorldDeckThumbScale);
                    hasPose = p != Vector2.Zero;
                }
                else
                {
                    var size = new Vector2(CardLayoutHelper.DECK_CARD_WIDTH, CardLayoutHelper.DECK_CARD_HEIGHT);
                    var p = seat switch
                    {
                        1 => anchors.First ??= DeckAnchorFor(1, size),
                        2 => anchors.Second ??= DeckAnchorFor(2, size),
                        _ => Vector2.Zero
                    };
                    pose = new CardPose(p, false, CardZoneScaleAnim.DeckThumbScale);
                    hasPose = p != Vector2.Zero;
                }
            }
            else if (zone == CardZone.Stack)
            {
                var p = anchors.Stack ??= StackAnchorFor(new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT));
                pose = new CardPose(p, true);
                hasPose = p != Vector2.Zero;
            }
            else if (_ledger.TryGet(r.StableId, out var prev) && prev.HasPose)
            {
                // 找不到节点也没有锚点（放逐/尚未布局）：沿用上一帧坐标，别退回 (0,0)
                pose = prev.Pose;
            }
            else
            {
                pose = new CardPose(Vector2.Zero, false);
                hasPose = false;
                // 【2026-11-06·B3】无节点也没有锚点 ⇒ 这张卡的迁移会被静默放弃（不播、不报错）。
                // 对手侧最容易撞上：牌库面板在上方，`ArrangeAll` 之后行高变化会让锚点在同一帧拿到 0。
                _lastAnchorMisses++;
            }

            _ledger.Set(new LedgerEntry
            {
                StableId = r.StableId,
                NodeKey = r.Uid,
                Pose = pose,
                HasPose = hasPose,
                Zone = zone,
                Seat = seat,
                LayoutSeat = layoutSeat,
                Hidden = r.IsHidden,
                HostUid = host,
                Pool = pool,
            });
        }

        /// <summary>节点当前朝上的是哪一面（三种卡 UI 都有 `IsFaceUp`；其它节点按正面记）。</summary>
        private static bool FaceUpOf(Control ui)
        {
            if (ui is CardUI c1) return c1.IsFaceUp;
            if (ui is CouncilCardUI c2) return c2.IsFaceUp;
            if (ui is AreaCardUI c3) return c3.IsFaceUp;
            return true;
        }

        // ============================================================
        // 【2026-11-04·M2】牌库进出（缺口②③）：抽牌飞行 / 洗回塞回牌堆
        // ------------------------------------------------------------
        // 为什么不能复用 `CardMoveAnim`：牌库里的"卡"是另一个节点（100×140 卡背缩略牌、
        // `ProcessMode=Disabled`、不带 uid），和手牌卡（140×196 真卡面）之间没有同一个 uid 的节点，
        // 所以"新节点回跳到旧位"这套完全不成立。两个方向因此各用一条通道：
        //  · 抽牌   → 给新节点补一条"牌库位"起点（`AddOriginPoses`），仍走 `ApplyAll`；
        //  · 洗回   → 把旧节点整块交给 `CardFlyLayer` 飞进牌堆（`AdoptFlyOutCards`）。
        // ============================================================

        private CardFlyLayer EnsureFlyLayer()
        {
            if (_flyLayer != null && GodotObject.IsInstanceValid(_flyLayer)) return _flyLayer;
            _flyLayer = new CardFlyLayer { Name = "CardFlyLayer" };
            AddChild(_flyLayer);
            return _flyLayer;
        }

        /// <summary>牌堆锚点：面板视觉中心 − 卡牌半尺寸（`GlobalPosition` 指左上角）。</summary>
        private static Vector2 FlyAnchorFor(Control pile, Vector2 cardSize)
        {
            if (pile == null || !GodotObject.IsInstanceValid(pile)) return Vector2.Zero;
            Rect2 r = pile.GetGlobalRect();
            if (r.Size.X <= 1f || r.Size.Y <= 1f) return Vector2.Zero;
            return r.Position + (r.Size - cardSize) * 0.5f;
        }

        /// <summary>
        /// 某座位牌库的锚点。座位→控件走视角归一。
        ///
        /// 【2026-11-06·B-2】**座位无法归属（-1）时必须返回 `Zero`（＝放弃本张），绝不回落世界牌堆。**
        /// 旧实现把"非 1/2"一律当世界牌堆，实测 `DeckAnchorFor(-1) = (70,480)` 与世界牌堆锚点**完全相同**
        /// ⇒ 玩家牌库的卡会横跨整个战场飞到画面另一侧的地区牌堆，然后消失，且不报错。
        /// 世界牌堆只服务地区卡（`CardPool.Area`），它的落点由 `AdoptFlyOutCards` 里显式分支给出，
        /// 不该由"座位号兜底"承担。
        /// </summary>
        private Vector2 DeckAnchorFor(int ownerSeat, Vector2 cardSize)
        {
            if (ownerSeat != 1 && ownerSeat != 2) return Vector2.Zero;
            return FlyAnchorFor(DeckZoneOf(ownerSeat), cardSize);
        }

        /// <summary>
        /// 【2026-11-06·A3】**给新节点补起点**：把规划器输出的迁移翻译成"本份 uid → 起点姿态"。
        ///
        /// 与旧实现的根本差别：**不再有判据**。旧版这里有四条独立猜测（抽牌按牌库条数预算、
        /// 宿主展开按 `poses.ContainsKey`、堆叠按 uid 比对），各自往同一张表里塞起点，
        /// 于是既要防重复又要防冲突，跨到对手区域就全靠"条数恰好对得上"。
        /// 现在起点全部来自账本（`_ledger`）：那张卡上一帧到底在哪、长什么样，是**记下来的**，不是推出来的。
        ///
        /// 三条早退都必须留着：
        ///  · `LeavesField` —— 那种方向的旧节点要整块飞走（见 `AdoptFlyOutCards`），新节点不存在；
        ///  · `poses.ContainsKey(ToUid)` —— 真节点旧位比账本更精确（同区重排/飞行中途被新快照追上）；
        ///  · `!HasFromPose` —— 上一帧没有可信坐标（区域面板未摆好），宁可不播，也不要从 (0,0) 飞。
        /// </summary>
        private void AddOriginPoses(Dictionary<string, CardPose> poses, GameSnapshot prev, GameSnapshot next, List<CardTransition> plan)
        {
            _lastDrawOrigins = 0;
            _lastHostReveals = 0;
            _lastAttachHides = 0;
            _lastStackOuts = 0;
            _lastTransitions = 0;
            _lastZoneChanges = 0;
            if (poses == null) return;

            if (AnimLogEnabled)
            {
                for (int s = 1; s <= 2; s++)
                    GD.Print($"[动画][计数] 座位{s} 牌库 {CountZoneOf(prev?.Zones, CardZone.Deck, s)}"
                        + $"→{CountZoneOf(next?.Zones, CardZone.Deck, s)}、"
                        + $"手牌 {CountZoneOf(prev?.Zones, CardZone.Hand, s)}"
                        + $"→{CountZoneOf(next?.Zones, CardZone.Hand, s)}");
            }


            int hidesThisFrame = 0;
            foreach (var t in plan)
            {
                // 【B3】计数放在所有早退之前：这里要回答的是"规划器认没认这条换桶"，
                // 与"起点最后由谁供（本方法 or `CaptureSnapshotPositions` 的实时旧位）"是两件事。
                if (t.Kind == TransitionKind.AttachHide) { _lastAttachHides++; hidesThisFrame++; }
                _lastTransitions++;
                if (t.Kind == TransitionKind.ZoneChange) _lastZoneChanges++;

                if (t.LeavesField) continue;                  // 旧节点整块飞走，见 AdoptFlyOutCards
                if (string.IsNullOrEmpty(t.ToUid)) continue;
                if (poses.ContainsKey(t.ToUid)) continue;
                if (!t.HasFromPose) continue;

                poses[t.ToUid] = t.FromPose;

                switch (t.Kind)
                {
                    case TransitionKind.DeckDraw: _lastDrawOrigins++; break;
                    case TransitionKind.AttachReveal: _lastHostReveals++; break;
                    case TransitionKind.StackOut: _lastStackOuts++; break;
                }

                if (AnimLogEnabled)
                    GD.Print($"[动画][迁移] {t.Kind} stable={t.StableId} {t.FromZone}(座{t.FromSeat})"
                        + $"→{t.ToZone}(座{t.ToSeat}) uid={t.ToUid}"
                        + $" 起点={PosText(t.FromPose.Pos)} scale={Script.IO.WebSafeText.Float(t.FromPose.Scale)}");
            }

            if (AnimLogEnabled)
                GD.Print($"[动画][迁移] 本份共 {plan.Count} 条、起点表 {poses.Count} 条、"
                    + $"账本 {_ledger.Count} 条、AttachHide {hidesThisFrame} 条");
        }

        private readonly HashSet<int> _transitionIds = new();

        /// <summary>
        /// 【2026-11-06·A3】规划本份快照的全部迁移。
        ///
        /// 三个桶各跑一次、**共用同一份账本**：玩家卡（`Zones`）、地区槽位（`AreaCards`）、
        /// 地区牌堆（`WorldDeckCards`）。地区池必须与玩家池分开 —— 两者都用 `Zone == Deck`
        /// 表示"牌库"，合并会让"玩家抽牌"和"地区补位"抢同一个锚点。
        ///
        /// 账本为空（首帧 / 刚切视角）⇒ 直接返回空表：没有"上一帧"就没有迁移，全部瞬现。
        /// </summary>

        private List<CardTransition> PlanTransitions(GameSnapshot next)
        {
            var list = new List<CardTransition>();
            if (next == null) return list;

            // 账本为空（首帧 / 刚切视角 / 刚重连）⇒ 没有"上一帧"就没有迁移，全部瞬现。
            if (_ledger.Count == 0) return list;
            // 在接管节点和更新账本之前，同步读完三个区域。
            CardTransitionPlanner.Append(_ledger.Entries, next.Zones, CardPool.Player, list, _transitionIds);
            CardTransitionPlanner.Append(_ledger.Entries, next.AreaCards, CardPool.Area, list, _transitionIds);
            CardTransitionPlanner.Append(_ledger.Entries, next.WorldDeckCards, CardPool.Area, list, _transitionIds);
            return list;
        }

        /// <summary>【2026-11-06·A1】某座位的某区条数（诊断用；与迁移规划器同口径，只数 `ZoneOwnerId`）。</summary>
        private static int CountZoneOf(List<ZoneCardRef> zones, CardZone zone, int seat)
        {
            if (zones == null) return -1;
            int n = 0;
            foreach (var c in zones)
                if (c != null && c.Zone == zone && c.ZoneOwnerId == seat) n++;
            return n;
        }

        /// <summary>
        /// 堆叠面板锚点（堆叠条目不是卡节点，只能拿面板当起点/终点）。
        ///
        /// 🔴 【2026-11-06·D2】不能直接用 `_stackContainer`：它是 `ScrollContainer` 里的
        /// `VBoxContainer`，**高度由内容撑开**。首张卡入堆叠时 `RefreshStackUI` 刚加完条目，
        /// VBox 的 `Size` 还是 0（布局要等下一帧 `NOTIFICATION_SORT_CHILDREN`）
        /// ⇒ `FlyAnchorFor` 返回 `Zero` ⇒ `AdoptFlyOutCards` 里 `if (to == Vector2.Zero) continue`
        /// 把整条通道静默跳过 —— 表现是"卡入堆叠时凭空消失，没有飞行"。
        ///
        /// 实测：入堆叠那一刻 `StackContainer rect=(26,280),(188,0)`（高 0），
        /// 而父容器 `StackScroll` 是 `(26,280),(188,504)` 有效。
        ///
        /// 所以锚点统一取**滚动区的顶部中央**，而不是容器中心：
        /// 堆叠条目从顶部往下排，新进来的那张要去的就是第一格的位置。
        /// 顺带解决"第一次落在顶部、之后落在中心"的跳变 —— 两种情况现在是同一个公式。
        /// </summary>
        private Vector2 StackAnchorFor(Vector2 cardSize)
        {
            Control host = _stackContainer?.GetParent() as Control;
            if (host == null || !GodotObject.IsInstanceValid(host)) host = _stackContainer;
            if (host == null || !GodotObject.IsInstanceValid(host)) return Vector2.Zero;

            Rect2 r = host.GetGlobalRect();
            if (r.Size.X <= 1f || r.Size.Y <= 1f) return Vector2.Zero;
            return r.Position + new Vector2((r.Size.X - cardSize.X) * 0.5f, 0f);
        }

        /// <summary>最近一次应用快照时"从堆叠结算出来"的张数（诊断用）。</summary>
        private int _lastStackOuts;

        /// <summary>【2026-11-06·D1】本份快照规划器认出的迁移**总条数**（含早退之前的全部，诊断/端到端断言用）。
        /// 0 而服务端状态确实变了 ⇒ 迁移判据没命中（例如夺控只改 `ControllerId` 那种）。</summary>
        private int _lastTransitions;

        /// <summary>其中"普通换区"（`ZoneChange`）的条数 —— 夺控换半边/跨座位移交都落在这一类。</summary>
        private int _lastZoneChanges;

        /// <summary>【2026-11-06·D2】本份快照 `ApplyAll`/`ApplyArea` 真正启动位移的张数
        /// （＝补起点那一路；飞行层接管那一路另计 `_lastDeckReturns`/`_lastStackIns`）。</summary>
        private int _lastMovedCards;

        /// <summary>最近一次应用快照时"飞进堆叠"的张数（诊断用）。</summary>
        private int _lastStackIns;

        /// <summary>【2026-11-06·S1b】最近一次离场接管中真正翻面的张数（`fromFace != toFace`，诊断/守门用）。</summary>
        private int _lastAdoptFlips;

        /// <summary>最近一次应用快照时"从牌库起飞"的张数（诊断用，进 `VerbosePresentation` 日志）。</summary>
        private int _lastDrawOrigins;

        /// <summary>最近一次应用快照时"从封印区/附属区展开出来"的张数（同上，诊断用）。</summary>
        private int _lastHostReveals;

        /// <summary>【2026-11-06·B3】最近一次应用快照时"折叠进宿主"（`AttachHide`）的张数（诊断用）。</summary>
        private int _lastAttachHides;

        /// <summary>【2026-11-06·B3】最近一次写账本时"既无可见节点、也无锚点"的条数（＝这些卡的迁移会被静默放弃）。</summary>
        private int _lastAnchorMisses;

        /// <summary>
        /// 【2026-11-06·A3】**改写旧节点方向**：本份快照里"旧节点不复存在"的迁移 —— 回牌库 / 入堆叠 /
        /// 地区卡回地区牌堆。这类动作在新快照里没有对应的卡节点（牌库与堆叠都不是 `CardUI`），
        /// 所以不能靠"给新节点补起点"，只能把**旧节点整块交给飞行层**。
        ///
        /// **必须在 `ApplySnapshot` 之前调用**（一进去 `ClearAllUI` 就把节点释放了）。
        ///
        /// 与旧实现的差别：不再需要"牌库条数增加"当守卫 —— 账本里明明白白记着那张卡上一帧在争夺区、
        /// 这一帧在牌库，这就是事实，不存在误判，也就不需要反例守卫。
        /// 入场朝向按**上一帧的面**保持（洗回牌库的卡在飞的过程中不翻面，落地交给牌堆本体）。
        /// </summary>
        // ============================================================
        // 【2026-11-07·P2】本地预测表现：松手即播 / 被拒回退 / 快照静默吸附
        //
        // 铁律：**只改表现，绝不写 Model**。这里不调用任何 `ZoneManager`/`CardManager` 写方法，
        // 服务端仍是唯一真相；预测只是"提前演一段可能被撤销的动画"。
        // ============================================================

        private sealed class LocalPresentation
        {
            public string IntentId;
            public int StableId;
            public GhostCard Ghost;
            public CardUI HandCard;   // 旧节点，仅用于"同一帧内"的恢复；跨快照一律按 StableId 重新找
            public float? PlayWait;
        }

        private readonly List<LocalPresentation> _localPresentations = new List<LocalPresentation>();

        /// <summary>
        /// 发送"出牌类"意图并**立刻**播预测表现（不等回包）。返回 IntentId，拒绝时据此精确撤销。
        /// 所有从手牌拖出的上行都走这里，保证预测范围由 <see cref="LocalPresentationPolicy"/> 统一裁决。
        /// </summary>
        private string SendPlayIntent(CardUI handCard, Vector2 dropCenter, PlayerIntent.Kind kind, params string[] args)
        {
            WebDiagnostics.Mark("play.submit", $"kind={kind} card={handCard?.Instance?.PlayerTemplate?.UID}"
                + $" uid={handCard?.Instance?.UID} target={args.ElementAtOrDefault(2)} area={args.ElementAtOrDefault(1)}"
                + $" council={args.Length > 2 && _councilCardUIMap.ContainsKey(args[2] ?? "")}");
            string intentId = _matchClient?.SendIntentAs(_actingSeat, kind, args);
            // 🔴 没发出去（断线/未接管）就**不许**改表现：否则手牌卡被藏起来、永远等不到回包，
            // 玩家会看到"这张牌凭空消失"。
            if (string.IsNullOrEmpty(intentId)) return intentId;
            // 【测试观测·GUI 注入】"从手牌打出"在这里**收口**：角色/事务/多目标/模式/额外费用
            // 各条分支都从这里上行，统一记一次。以前只在最后那段 `SendPlayIntent` 之后补记
            // （`NotePlayCardIntentForTest`），而多目标/模式分支都是提前 return ⇒ 那些路径在
            // 测试里永远读不到"已上行 PlayCard"，只能靠日志猜。
            if (kind == PlayerIntent.Kind.PlayCard && args != null && args.Length > 0)
                NotePlayCardIntentForTest(args[0],
                    args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : null);
            // 核心角色可能还要确认休整费用。等待权威移区后再离开核心区。
            if (handCard?.Instance?.CurrentZone != CardZone.CoreZone)
                BeginLocalPresentation(handCard, intentId, dropCenter, kind);
            WebDiagnostics.Mark("play.preview.done", intentId);
            return intentId;
        }

        /// <summary>
        /// 松手即播：手牌原卡隐藏（原位留空，等快照重排），落点放一张轻量预测卡（`GhostCard`）。
        ///
        /// 预测牌直接显示在箭头落点，并由权威快照接管后续动画。
        /// </summary>
        private void BeginLocalPresentation(CardUI handCard, string intentId, Vector2 dropCenter, PlayerIntent.Kind kind)
        {
            if (!LocalPresentationPolicy.AllowsCardMove(kind)) return;
            if (handCard == null || !GodotObject.IsInstanceValid(handCard) || handCard.Instance == null) return;
            var layer = EnsureFlyLayer();
            if (layer == null || !GodotObject.IsInstanceValid(layer)) return;

            var inst = handCard.Instance;
            var tmpl = inst.PlayerTemplate;
            string artPath = CardArtPath.ForTemplate(tmpl, inst.UID);
            // 【A-2】统一入口。Web 上如果这张图还没下到，宁可用卡背起飞也不要闪空白正面
            // （手牌里的卡通常已经预热进缓存，实际很难走到 faceUp:false 这条）。
            var tex = string.IsNullOrEmpty(artPath) ? null : CardArtStore.Get(artPath);

            var ghost = GhostCard.Create(tex, faceUp: tex != null, sourceStableKey: inst.StableId.ToString());
            var size = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
            layer.AddChild(ghost);
            ghost.GlobalPosition = dropCenter - size / 2f;   // 让"卡心"对准松手点
            if (tmpl?.IsTaskArea == true) ghost.UseTaskArt(artPath);
            if (kind == PlayerIntent.Kind.PlayCard) ghost.AnticipatePlay();

            handCard.Visible = false;   // 手牌原位留空（布局仍占位），快照到达后整排重排

            _localPresentations.Add(new LocalPresentation
            {
                IntentId = intentId,
                StableId = inst.StableId,
                Ghost = ghost,
                HandCard = handCard,
                PlayWait = kind == PlayerIntent.Kind.PlayCard ? 0f : null,
            });
            GD.Print($"[P2] 松手即播：{tmpl?.CardName}（{kind}，intent={intentId ?? "?"}）");
        }

        /// <summary>
        /// 【P1b】撤销一条本地表现（服务端拒绝时调用）：手牌卡恢复可见，预测卡飞回手牌位后自毁。
        /// **只回退表现**——Model 从未被改过，所以不需要也不允许"回滚状态"。
        /// </summary>
        private void CancelLocalPresentation(string intentId)
        {
            if (string.IsNullOrEmpty(intentId)) return;
            for (int i = _localPresentations.Count - 1; i >= 0; i--)
            {
                var p = _localPresentations[i];
                if (p.IntentId != intentId) continue;

                RestoreHandCard(p);
                if (p.Ghost != null && GodotObject.IsInstanceValid(p.Ghost))
                {
                    var layer = EnsureFlyLayer();
                    Vector2 from = p.Ghost.GlobalPosition;
                    Vector2 home = p.HandCard != null && GodotObject.IsInstanceValid(p.HandCard)
                        ? p.HandCard.GlobalPosition
                        : from;
                    // 飞回去（落地自毁）；原地（<12px）则直接销毁
                    if (layer == null || !layer.Adopt(p.Ghost, from, home, true, true))
                        p.Ghost.QueueFree();
                }
                _localPresentations.RemoveAt(i);
                GD.Print($"[P2] 预测撤销（被拒）：intent={intentId}");
                return;
            }
        }

        /// <summary>
        /// 【P4】快照到达后的**静默吸附**：以服务端快照为准，不重播整段动画。
        ///  · 卡已不在手牌 ⇒ 服务端接受了这次出牌 ⇒ 预测卡静默销毁（真实卡已经在新位置）；
        ///  · 卡仍在手牌 ⇒ 还没处理到（或换了一份无关快照）⇒ 预测保留，并把重建后的手牌节点重新隐藏，
        ///    否则会出现"手牌里又冒出一张 + 落点还留着一张"的重影。
        /// </summary>
        private void SyncLocalPresentations()
        {
            if (_localPresentations.Count == 0) return;

            var hand = _matchClient?.ClientZoneManager?.GetZoneCards(CardZone.Hand, _viewSeat);
            for (int i = _localPresentations.Count - 1; i >= 0; i--)
            {
                var p = _localPresentations[i];
                if (p.Ghost == null || !GodotObject.IsInstanceValid(p.Ghost))
                {
                    _localPresentations.RemoveAt(i);
                    continue;
                }

                bool stillInHand = false;
                if (hand != null)
                    foreach (var c in hand)
                        if (c != null && c.StableId == p.StableId) { stillInHand = true; break; }

                if (stillInHand)
                {
                    // 【批4·2026-11-12 用户实测·XQ020】卡还在手牌 ⇒ 服务端**没有**把这张牌打出去。
                    //  · 本座位仍有未答决策 / 有开着的取目标窗 ⇒ 流程还在进行，继续等（旧行为）；
                    //  · 都没有 ⇒ 这次打出已经被中止（玩家取消 / 组合非法 / 超时）。
                    //    旧实现一律"预测保留"，结果是预测卡永远停在落点、手牌那张被藏起来
                    //    —— 用户看到的就是"卡在手牌区外不回手牌"。
                    if (LocalPresentationRollback.ShouldRollback(stillInHand: true,
                            hasOpenDecision: HasOpenLocalDecisionForSeat(_viewSeat)))
                    {
                        GD.Print($"[P2] 快照显示卡仍在手牌且本座位无未答决策 ⇒ 判定打出中止，回退预测表现（intent={p.IntentId}）");
                        CancelLocalPresentation(p.IntentId);
                        continue;
                    }
                    var ui = FindCardUiByStableId(p.StableId);
                    if (ui != null) ui.Visible = false;   // 重建后的新节点默认可见，必须重新隐藏
                    continue;
                }

                p.Ghost.QueueFree();
                _localPresentations.RemoveAt(i);
            }
        }

        /// <summary>
        /// 【P5】清掉所有预测表现（换视角 / 换局 / 离开战场时调用）。
        ///
        /// 为什么必须清而不是"等快照吸附"：`SyncLocalPresentations` 的判据是"这张卡还在不在**当前视角的**手牌里"，
        /// 换视角后那个座位根本不存在，判据恒为"不在手牌"⇒ 预测卡会被当成"已接受"，静默销毁但**手牌不复位**；
        /// 而旧视角里被 `Visible=false` 的那张卡又随全量重建复活。两头都错，所以入口处一次性清干净。
        /// </summary>
        private void ClearLocalPresentations()
        {
            if (_localPresentations.Count == 0) return;
            int n = _localPresentations.Count;
            foreach (var p in _localPresentations)
            {
                RestoreHandCard(p);
                if (p.Ghost != null && GodotObject.IsInstanceValid(p.Ghost)) p.Ghost.QueueFree();
            }
            _localPresentations.Clear();
            GD.Print($"[P5] 清理预测表现 {n} 条（换视角/换局）");
        }

        private void RestoreHandCard(LocalPresentation p)
        {
            if (p.HandCard != null && GodotObject.IsInstanceValid(p.HandCard)) p.HandCard.Visible = true;
            var ui = FindCardUiByStableId(p.StableId);
            if (ui != null) ui.Visible = true;
        }

        /// <summary>
        /// 【批4·2026-11-12】该座位是否**还有开着的本地决策**（取目标态 / 一个窗多选 / 未回包的决策请求）。
        /// 用途：`SyncLocalPresentations` 判"预测卡该不该回退"——还开着窗说明这次打出仍在进行中，
        /// 一律保留；一个都不剩才认定被中止（取消/组合非法/超时），把预测表现回退。
        /// </summary>
        private bool HasOpenLocalDecisionForSeat(int seat)
        {
            if (_activationSelectionBusy) return true;
            if (_onlineMultiPickRequest != null) return true;
            if (_pendingChoiceTargetRequest != null) return true;
            if (_unansweredChoiceBySeat.TryGetValue(seat, out int n) && n > 0) return true;
            return false;
        }

        /// <summary>
        /// 【测试入口·批5·2026-11-12】按 UID 起一条本地预测表现，等价于"玩家松手那一刻"的表现层状态
        /// （手牌原卡隐藏 + 落点放一张预测卡）。用于验证"服务端拒绝/中止后必须回退"这条链路，
        /// 而不必在 headless 下真的造出一次拖拽 + 多选窗。
        /// </summary>
        internal bool BeginLocalPresentationForTest(string uid, string intentId)
        {
            var ui = CardUIForTest(uid);
            if (ui == null || !GodotObject.IsInstanceValid(ui)) return false;
            BeginLocalPresentation(ui, intentId, ui.GlobalPosition + new Vector2(44, 44), PlayerIntent.Kind.PlayCard);
            return _localPresentations.Count > 0;
        }

        /// <summary>【测试观测口·批5】尚未对账掉的本地预测条数（健康值：一次快照之后归零）。</summary>
        internal int PendingLocalPresentationCountForTest => _localPresentations.Count;

        /// <summary>【测试观测口·批5】快照队列里是否还有待应用快照 / 是否处于延后窗口。</summary>
        internal bool SnapshotPendingForTest => _snapshotQueue.HasPending;
        internal bool SnapshotDeferredForTest => _snapshotQueue.IsDeferred;

        /// <summary>按节点反查预测记录（被隐藏的手牌节点 → 它对应的那条预测）。</summary>
        private LocalPresentation FindLocalPresentationByNode(Node node)
        {
            if (node == null) return null;
            foreach (var p in _localPresentations)
                if (p.HandCard != null && ReferenceEquals(p.HandCard, node)) return p;
            return null;
        }

        /// <summary>
        /// 【P6】把一条预测记录"移交"给飞行层：预测卡从此由 `CardFlyLayer` 负责，落地自毁。
        /// 从列表里摘掉是为了让 `SyncLocalPresentations` 不再管它（否则它会当成"卡还在手牌"去隐藏，
        /// 或者当成"已接受"当场 `QueueFree`，把刚起飞的动画掐掉）。
        /// </summary>
        private void ConsumeLocalPresentation(LocalPresentation p)
        {
            if (p == null) return;
            _localPresentations.Remove(p);
            p.HandCard = null;   // 旧节点交给 `ClearAllUI`，这里不再持有
            p.Ghost = null;      // 预测卡已交给飞行层
        }

        private CardUI FindCardUiByStableId(int stableId)
        {
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui != null && GodotObject.IsInstanceValid(ui) && ui.Instance != null
                    && ui.Instance.StableId == stableId)
                    return ui;
            }
            return null;
        }

        private void AdoptFlyOutCards(GameSnapshot prev, GameSnapshot next, HashSet<string> explicitMoves, List<CardTransition> transitions)
        {
            _lastDeckReturns = 0;
            _lastStackIns = 0;
            _lastAdoptFlips = 0;
            if (next == null) return;

            // 【S5】本批已起飞的起点：一次洗回/清场多张时，同锚点的第 2、3 张依次推迟，
            // 否则三张从同一像素起飞会完全重叠（肉眼读作"只飞了一张"）。
            var batchStarts = new List<Vector2>();


#if GODOT_WEB
            int returns = 0;
            foreach (var move in transitions)
                if (move.Kind == TransitionKind.DeckReturn && move.FromZone == CardZone.AreaZone) returns++;
#endif
            foreach (var t in transitions)
            {
                if (!t.LeavesField || explicitMoves.Contains(t.FromNodeKey)) continue;
                if (string.IsNullOrEmpty(t.FromNodeKey)) continue;

                Control ui = FindUiByKey(t.FromNodeKey);
                if (ui != null && !GodotObject.IsInstanceValid(ui)) ui = null;

                // 🔴【P6】被"松手即播"隐藏的手牌：`Visible=false` 只是预测的遮蔽，**不是**"折叠成角标"。
                // 旧判据 `!ui.IsVisibleInTree() ⇒ continue` 会把它一律当成看不见 ⇒ 真机表现是
                // "自己的卡从手牌打出、入堆叠时完全没有动画"（对手没有预测，所以照旧有动画）。
                // 这里改用**预测卡接着飞**：它正停在玩家松手的位置，从那儿飞向堆叠/牌堆是续上，
                // 而不是"从手牌再起飞一次"（那会让卡先跳回手牌，读作动作倒流）。
                Control fly = ui;
                LocalPresentation pending = null;
                if (ui == null || !ui.IsVisibleInTree())
                {
                    pending = FindLocalPresentationByNode(ui);
                    fly = null;
                    if (pending != null) fly = pending.Ghost;
                    if (fly != null && !IsInstanceValid(fly)) fly = null;
                }
                bool anchorFlight = fly == null;
                if (anchorFlight && !t.HasFromPose) continue;
                if (fly == ui && ui is CardUI dragging && (dragging.IsDragging || dragging.FreezeSmoothMove))
                    continue;                              // 拖拽中/窗口内的卡位置不归排版管，抢过来会打架

                Vector2 from = fly?.GlobalPosition ?? t.FromPose.Pos;
                var size = fly?.Size ?? new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
                Vector2 to;
                bool shrinkToThumb = false;
                float toScale = 1f;

                if (t.Kind == TransitionKind.StackIn)
                {
                    to = StackAnchorFor(size);
                }
                else if (t.Pool == CardPool.Area)
                {
                    // 地区卡回地区牌堆：锚点按**牌堆卡背的真实尺寸**（140×100）算，并缩到缩略比例。
                    // 【2026-11-06·B4】原实现按地区卡真身 196×140 算且不缩放 ⇒ 落点偏 (-28,-20)
                    // 且"全尺寸飞进去、落地瞬间缩成卡背"。
                    to = FlyAnchorFor(_worldDeckZone,
                        new Vector2(CardLayoutHelper.WORLD_DECK_CARD_WIDTH, CardLayoutHelper.WORLD_DECK_CARD_HEIGHT));
                    shrinkToThumb = true;
                    toScale = CardZoneScaleAnim.WorldDeckThumbScale;
                }
                else
                {
                    // 【2026-11-04·M5】终点锚点必须按**牌堆缩略尺寸**算：飞行途中卡会缩到 0.714，
                    // 而 `Scale` 绕卡心缩放 ⇒ 落点左上角＝面板中心 − 缩略半尺寸，视觉中心才与牌堆对齐。
                    to = DeckAnchorFor(t.ToSeat, new Vector2(CardLayoutHelper.DECK_CARD_WIDTH, CardLayoutHelper.DECK_CARD_HEIGHT));
                    shrinkToThumb = true;
                    toScale = CardZoneScaleAnim.DeckThumbScale;
                }
                if (to == Vector2.Zero) continue;

                // 【2026-11-06·S1b】落地朝向由**目的区域语义**决定，不得照抄起点朝向：
                // 入堆叠 ⇒ 正面（公开区，对手的卡背要翻过来）；回牌库 ⇒ 卡背。
                // 照抄起点会让"对手打出"变成 背面→背面 ⇒ Flips=false ⇒ 既不换面也不播翻转曲线。
                bool toFace = CardFlyLayer.LandingFaceUp(t.Kind);
                // 【2026-11-30·秘密计划堆叠脱敏】入堆叠的条目若是「秘密打出」且对手视角牌面隐藏，
                // 落地**仍是卡背**：这张卡的落点节点本身是一张占位卡背（快照里没有模板/卡图），
                // 若按"堆叠＝公开区"翻成正面，玩家看到的就是"卡背飞过去变成一张白卡"。
                var stackCard = toFace
                    ? next.Zones?.Find(card => card.StableId == t.StableId)
                    : null;
                if (toFace && (stackCard?.IsHidden == true || next.Stack?.Any(entry =>
                    entry.IsCard && entry.SourceUid == t.ToUid && entry.FaceDown) == true)) toFace = false;

                bool stackIn = t.Kind == TransitionKind.StackIn;
#if GODOT_WEB
                // 批量归底不搬运整棵交互节点树。原节点仍由争夺区差量刷新回收。
                if (returns >= 3 && t.Kind == TransitionKind.DeckReturn && t.FromZone == CardZone.AreaZone &&
                    pending == null && fly is CardUI source && source.ReturnFlightTexture is Texture2D art &&
                    CardFlyLayer.ShouldFly(from, to, true, toFace))
                {
                    fly = EnsureFlyLayer().RentReturn(source, art, Script.IO.WebSafeText.Int(t.StableId));
                    source.Hide();
                    anchorFlight = true;
                }
                else
#endif
                if (stackIn && ReferenceEquals(fly, ui) && ui != null)
                {
                    // 跨区飞行使用独立卡图。手牌和堆叠控件由各自的区域管理。
                    fly = CreateStackFlightCard(t.StableId, ui, toFace ? stackCard : null);
                    from = fly.GlobalPosition;
                    anchorFlight = true;
                }
                else if (anchorFlight)
                {
                    fly = MakePileFlightCard(prev, t, toFace ? stackCard : null);
                    from = fly.GlobalPosition;
                }

                bool fromFace = fly is CardUI f1 ? f1.IsFaceUp
                              : fly is CouncilCardUI f2 ? f2.IsFaceUp
                              : fly is AreaCardUI f3 ? f3.IsFaceUp
                              : fly is GhostCard g4 ? g4.IsFaceUp   // 【P6】预测卡接着飞：按它此刻画着的面
                              : true;

                if (ReferenceEquals(fly, ui))
                {
                    _cardUIMap.Remove(t.FromNodeKey);
                    _councilCardUIMap.Remove(t.FromNodeKey);
                    _graveyardCardUIMap.Remove(t.FromNodeKey);
                    _areaCardUIMap.Remove(t.FromNodeKey);
                }

                if (stackIn && pending != null)
                    from = CardLayoutHelper.VisualGlobalRect(fly).GetCenter() - fly.Size / 2f;
                float delay = CardFlyLayer.StaggerDelay(batchStarts, from);
                bool adopted = EnsureFlyLayer().Adopt(fly, from, to, fromFace, toFace,
                    stackIn ? CardFlyLayer.PlayDuration : CardFlyLayer.DefaultDuration,
                    shrinkToThumb ? toScale : 1f, delay,
                    onLanded: stackIn ? () => FinishStackInFlight(t.StableId) : null, settle: stackIn,
                    trackTarget: stackIn ? () => StackLandingTarget(t.StableId, size, to) : null);
                if (adopted)
                {
                    if (stackIn) _stackInFlights.Add(t.StableId);
                    batchStarts.Add(from);
                    if (fromFace != toFace) _lastAdoptFlips++;   // 测试观测：本次真的翻面了几张
                }
                else if ((pending != null || anchorFlight) && GodotObject.IsInstanceValid(fly))
                {
                    // 飞行层拒收（例如位移小于阈值）：预测卡已不在 `_localPresentations` 里，
                    // 没有别人会释放它 —— 必须自己收掉，否则会永远停在落点变成"多出来的一张"。
                    fly.QueueFree();
                }
                if (pending != null) ConsumeLocalPresentation(pending);

                if (t.Kind == TransitionKind.StackIn) _lastStackIns++;
                else _lastDeckReturns++;
            }
        }

        /// <summary>四张登记表里按 uid 找节点（统一入口，避免每条通道各写一遍 if-else 链）。</summary>
        private Control FindUiByKey(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            if (_cardUIMap.TryGetValue(uid, out var c) && c != null) return c;
            if (_councilCardUIMap.TryGetValue(uid, out var cc) && cc != null) return cc;
            if (_graveyardCardUIMap.TryGetValue(uid, out var g) && g != null) return g;
            if (_areaCardUIMap.TryGetValue(uid, out var a) && a != null) return a;
            return null;
        }

        /// <summary>最近一次应用快照时"飞回牌库"的张数（诊断用）。</summary>
        private int _lastDeckReturns;

        // ============================================================
        // 【2026-11-04·M3】淡入淡出（堆叠条目 / cat-2 折叠）
        // ============================================================

        /// <summary>每帧推进淡入淡出。零任务时常态零开销。</summary>
        private void TickUiFades(float delta)
        {
            if (_uiFades.Count == 0) return;

            for (int i = _uiFades.Count - 1; i >= 0; i--)
            {
                var j = _uiFades[i];
                if (j.Node == null || !GodotObject.IsInstanceValid(j.Node))
                {
                    _uiFades.RemoveAt(i);
                    continue;
                }

                j.T += delta / Mathf.Max(0.02f, j.Duration);
                float t = Mathf.Clamp(j.T, 0f, 1f);

                switch (j.Mode)
                {
                    case UiFadeMode.FadeIn:
                        j.Node.Modulate = new Color(1f, 1f, 1f, t);
                        if (t >= 1f)
                        {
                            j.Node.Modulate = Colors.White;
                            _uiFades.RemoveAt(i);
                            continue;
                        }
                        break;

                    case UiFadeMode.FadeOutFree:
                        j.Node.Modulate = new Color(1f, 1f, 1f, 1f - t);
                        if (t >= 1f)
                        {
                            j.Node.QueueFree();
                            _uiFades.RemoveAt(i);
                            continue;
                        }
                        break;

                    case UiFadeMode.CollapseHide:
                        // 缩到 0.55 再淡出：读作"这张卡被折叠进宿主卡的角标里"。
                        // 【2026-11-06·B3】缩放必须走 `CardUI.SetCollapseScale` —— 它的 `Scale`
                        // 唯一写入出口是 `ApplyVisualScale()`，这里直接写会被每帧覆写（等于没播）。
                        float cs = Mathf.Lerp(j.ScaleFrom.X, j.ScaleTo.X, t);
                        if (j.Node is CardUI fadeCard) fadeCard.SetCollapseScale(cs);
                        else j.Node.Scale = new Vector2(cs, cs);
                        // 起始不透明度由 `AlphaFrom` 给（默认 1）：接续被打断的折叠时从当前值继续淡出
                        j.Node.Modulate = new Color(1f, 1f, 1f, Mathf.Lerp(j.AlphaFrom, 0f, t));
                        if (t >= 1f)
                        {
                            j.Node.Visible = false;
                            if (j.Node is CardUI doneCard) doneCard.ResetCollapseScale();
                            else j.Node.Scale = Vector2.One;   // 还原，免得下次展开时带着旧缩放
                            j.Node.Modulate = Colors.White;
                            _uiFades.RemoveAt(i);
                            continue;
                        }
                        break;

                    case UiFadeMode.StackRetire:
                        // 已脱离滚动列表。绕中心放大，不把缩放产生的左上角偏移写回下一帧。
                        float drift = CardFlyLayer.Progress(t);
                        j.Node.Scale = j.ScaleFrom.Lerp(j.ScaleTo, drift);
                        j.Node.Position = j.PosFrom - new Vector2(0f, StackRetireDrift * drift);
                        // 连续快照可能在淡入首帧就结算，给还没显现的效果留约 60ms 补足可见度。
                        float opacity = j.AlphaFrom;
                        if (j.ScaleTo.X > 1f && opacity < 0.75f)
                            opacity = Mathf.Lerp(opacity, 0.75f, Mathf.SmoothStep(0f, 0.22f, t));
                        j.Node.Modulate = new Color(1f, 1f, 1f, opacity * (1f - Mathf.SmoothStep(0f, 1f, t)));
                        if (t >= 1f)
                        {
                            j.Node.QueueFree();
                            _uiFades.RemoveAt(i);
                            continue;
                        }
                        break;

                    default:
                        _uiFades.RemoveAt(i);
                        continue;
                }

                _uiFades[i] = j;
            }
        }

        private void StartFade(Control node, UiFadeMode mode, Vector2 scaleFrom, Vector2 scaleTo,
            float duration = UiFadeDuration, float alphaFrom = 1f)
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            _uiFades.Add(new UiFadeJob
            {
                Node = node,
                Mode = mode,
                T = 0f,
                Duration = duration,
                ScaleFrom = scaleFrom,
                ScaleTo = scaleTo,
                AlphaFrom = Mathf.Clamp(alphaFrom, 0f, 1f),
                PosFrom = node.Position,   // StackRetire 在飞行层内的布局位置
            });
        }

        /// <summary>新条目淡入：先设成全透明，读作"推进堆叠"而不是"啪一下出现"。</summary>
        private void StartFadeIn(Control node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            node.Modulate = new Color(1f, 1f, 1f, 0f);
            StartFade(node, UiFadeMode.FadeIn, Vector2.One, Vector2.One);
        }

        /// <summary>
        /// 旧堆叠条目退场：**不能**直接 `QueueFree`（`_stackContainer` 是 `VBoxContainer`，
        /// 新条目会立刻顶到它的位置 ⇒ 视觉上"上一条忽然变成了下一条"）。
        /// 所以搬到飞行层（绝对层、不吃布局）原地淡出后再释放。
        ///
        /// 【2026-11-07·S7b】改走 `StackRetire`：0.28s + 18px 上浮。原先与常规淡出共用 0.14s，
        /// 真机上只有 8 帧、且和"VBox 里剩下的条目整体上移一格"叠在一起，用户完全看不出
        /// "有一条结算完了"（报"没明显效果"）。起始透明度取条目**当前**值，接续被打断的淡入。
        /// </summary>
        private void RetireStackEntry(StackEntryUI old)
        {
            if (old == null || !GodotObject.IsInstanceValid(old)) return;
            _uiFades.RemoveAll(job => job.Node == old && job.Mode == UiFadeMode.FadeIn);
            if (old.IsCardEntry && old.Entry.SourceCard is { } card && _stackFlightDepartures.Contains(card.StableId))
            {
                old.Hide();
                old.GetParent()?.RemoveChild(old);
                old.QueueFree();
                return;
            }
            Vector2 gp = old.GlobalPosition;
            Vector2 sz = old.Size;
            float alphaFrom = old.Modulate.A;

            old.GetParent()?.RemoveChild(old);
            EnsureFlyLayer().AddChild(old);
            old.ZAsRelative = true;
            old.ZIndex = 0;
            old.Size = sz;
            old.GlobalPosition = gp;
            old.MouseFilter = Control.MouseFilterEnum.Ignore;
            old.PivotOffset = sz / 2f;
            var endScale = old.IsCardEntry ? Vector2.One : Vector2.One * EffectRetireScale;
            StartFade(old, UiFadeMode.StackRetire, Vector2.One, endScale, StackRetireDuration, alphaFrom);
        }

        private sealed class PublicMovePlayback
        {
            public string Uid;
            public Vector2 Origin;
            public Texture2D Art;
            public List<PublicZoneMoveSnap> Moves;
        }

        private List<PublicMovePlayback> CapturePublicMoves(GameSnapshot prev, GameSnapshot next)
        {
            var result = new List<PublicMovePlayback>();
            if (prev == null || next.PublicZoneMoves == null) return result;
            long after = prev.PublicZoneMoves?.LastOrDefault()?.Seq ?? 0;
            bool anyNew = false;
            foreach (var move in next.PublicZoneMoves)
                if (move.Seq > after) { anyNew = true; break; }
            if (!anyNew) return result;
            var batches = next.PublicZoneMoves.Where(move => move.Seq > after).GroupBy(move => move.CardUid);
            foreach (var moves in batches)
            {
                if (FindUiByKey(moves.Key) is not CardUI ui || !ui.IsVisibleInTree() || !ui.IsFaceUp
                    || ui.Instance?.PlayerTemplate == null || !moves.First().Zone.IsGraveyardLike()
                    || FlyAnchorFor(GraveZoneOf(moves.First().Seat), ui.Size) == Vector2.Zero) continue;
                var art = CardArtStore.Get(CardArtPath.ForTemplate(ui.Instance.PlayerTemplate, moves.Key));
                if (art == null) continue;
                result.Add(new PublicMovePlayback
                {
                    Uid = moves.Key,
                    Origin = ui.GlobalPosition,
                    Art = art,
                    Moves = moves.ToList(),
                });
            }
            return result;
        }

        private void PlayPublicMoves(List<PublicMovePlayback> paths)
        {
            foreach (var path in paths)
            {
                var landingUi = FindUiByKey(path.Uid) as CardUI;
                var last = path.Moves[^1];
                bool matchesLanding = landingUi?.Instance?.CurrentZone == last.Zone
                    && landingUi.Instance.ZoneDetailId == last.AreaUid;
                var ghost = GhostCard.Create(path.Art, true, path.Uid);
                var layer = EnsureFlyLayer();
                var waypoints = new Queue<Vector2>();
                foreach (var move in path.Moves)
                {
                    var waypoint = move.Zone.IsGraveyardLike()
                        ? FlyAnchorFor(GraveZoneOf(move.Seat), ghost.Size)
                        : matchesLanding && ReferenceEquals(move, last)
                            ? landingUi.GlobalPosition : path.Origin;
                    if (waypoint != Vector2.Zero) waypoints.Enqueue(waypoint);
                }

                layer.AddChild(ghost);
                ghost.GlobalPosition = path.Origin;
                _publicMoveGhosts.Add(ghost);
                bool restoreLanding = matchesLanding && landingUi.Visible;
                if (restoreLanding) landingUi.Hide();

                void PlayNext()
                {
                    while (waypoints.TryDequeue(out var to))
                        if (layer.Adopt(ghost, ghost.GlobalPosition, to, true, true,
                                keepOnLand: true, onLanded: PlayNext))
                            return;

                    _publicMoveGhosts.Remove(ghost);
                    ghost.QueueFree();
                    if (restoreLanding && GodotObject.IsInstanceValid(landingUi)) landingUi.Show();
                }

                PlayNext();
            }
        }

        private void TickSnapshotAndChoices(double delta)
        {
            if (_taskRegionFlightCount > 0) return;
            if (_covertShuffles.Count > 0)
            {
                if (HasChoicePresentationInProgress()) return;
                while (_covertShuffles.TryDequeue(out var shuffle))
                    if (PlayCovertShuffle(shuffle)) return;
            }
            if (_choicesAwaitingPresentation.Count == 0)
            {
                PumpSnapshotQueue(delta);
                return;
            }

            // 等待选择期间，保留正在播动画的卡片节点，避免后续快照重建打断播放。
            if (HasChoicePresentationInProgress()) return;
            if (_choicesAwaitingPresentation.TryPeek(out var waiting) && !PrepareChoiceSeat(waiting)) return;

            // 旧遏制窗会冻结快照应用。收到下一条请求后，先释放冻结再应用其盘面。
            if (_allocRequest != null) ClearOnlineAreaAllocation();

            var displayed = _snapshotQueue.Applied;
            PumpSnapshotQueue(delta);
            if (PhaseInputLocked || _snapshotQueue.HasPending || !ReferenceEquals(displayed, _snapshotQueue.Applied)) return;
            if (_choicesAwaitingPresentation.TryDequeue(out var request)) OpenClientChoiceRequest(request);
        }

        private bool HasChoicePresentationInProgress()
            => _uiFades.Count > 0
                || (_flyLayer != null && GodotObject.IsInstanceValid(_flyLayer) && _flyLayer.ActiveCount > 0)
                || AnyCardFlying()
                || _cardUIMap.Values.Any(node => node is CardUI card && GodotObject.IsInstanceValid(card)
                    && !card.FreezeSmoothMove && !card.IsDragging
                    && (card.IsFlipping || card.IsRotatingTapped || card.IsZoneScaling));

        /// <summary>
        /// 【WM045·2026-12-08】把"本批洗混组"的节点先藏起来（快照已把它们重建成洗后的排列）。
        ///
        /// 只在"有洗混待播"时动；只藏本组（地区＋控制者＋暗藏）——其它控制者的暗藏者不参与、不得隐藏。
        /// 隐藏的节点由 `PlayCovertShuffle` 的散开落地回调 `Show()` 回来（那时它已经站在权威新槽位上）。
        /// 若动画因数量不符被丢弃（见 `PlayCovertShuffle`），在那里一并恢复，绝不留"永久隐身"的卡。
        /// </summary>
        private void FreezeCovertShuffleNodes()
        {
            if (_covertShuffles.Count == 0) return;
            foreach (var pending in _covertShuffles)
            {
                foreach (var uid in pending.From.Keys)
                {
                    var ui = FindUiByKey(uid) as CardUI;
                    if (ui != null && GodotObject.IsInstanceValid(ui)) ui.Hide();
                }
            }
        }

        /// <summary>
        /// 【WM045·测试观测口】在"快照已应用、匿名动画尚未起播"这一帧，把本组每张卡的
        /// `CardUI.Visible` 记下来（见 `CovertShuffleAppliedVisibleForTest`）。
        ///
        /// 放在 `MarkApplied` 之后：修复里那道冻结排在它前面 ⇒ 记到的是"冻结之后"的呈现态。
        /// 没有洗混在等时清空，避免上一轮的残留被误读成本轮的观测值。
        /// </summary>
        private void RecordCovertShuffleAppliedVisibility()
        {
            if (_covertShuffles.Count == 0)
            {
                CovertShuffleAppliedVisibleForTest = null;
                return;
            }
            var trace = new Dictionary<string, bool>();
            foreach (var pending in _covertShuffles)
            {
                foreach (var uid in pending.From.Keys)
                {
                    var ui = FindUiByKey(uid) as CardUI;
                    trace[uid] = ui != null && GodotObject.IsInstanceValid(ui) && ui.Visible;
                }
            }
            CovertShuffleAppliedVisibleForTest = trace;
        }

        // StackPush/Pop 不一定伴随卡片变化。diff 未覆盖的顺序、属性和地区卡也必须核对，
        // 避免在换区、翻面、改变控制权、牌面数值更新时跳过战场重建。
        internal static bool StackOnlyChange(GameSnapshot prev, GameSnapshot next, List<RenderCommand> cmds)
        {
            if (prev == null || next == null || cmds.Count == 0 ||
                prev.CoreAreaPlayers == null || next.CoreAreaPlayers == null ||
                prev.HeadquartersPlayers == null || next.HeadquartersPlayers == null ||
                prev.CoreRestMarks == null || next.CoreRestMarks == null) return false;
            foreach (var cmd in cmds)
                if (cmd?.Kind is not (RenderCommand.CmdKind.StackPush or RenderCommand.CmdKind.StackPop))
                    return false;
            return prev.CombatAreaNo == next.CombatAreaNo
                && prev.CoreAreaPlayers.SequenceEqual(next.CoreAreaPlayers)
                && prev.HeadquartersPlayers.SequenceEqual(next.HeadquartersPlayers)
                && prev.CoreRestMarks.Count == next.CoreRestMarks.Count
                && prev.CoreRestMarks.All(p => next.CoreRestMarks.TryGetValue(p.Key, out int n) && n == p.Value)
                && SameCards(prev.AreaCards, next.AreaCards)
                && SameCards(prev.WorldDeckCards, next.WorldDeckCards)
                && SameCards(prev.Zones, next.Zones);

            static bool SameCards(List<ZoneCardRef> left, List<ZoneCardRef> right)
            {
                if (ReferenceEquals(left, right)) return true;
                if (left == null || right == null || left.Count != right.Count) return false;
                for (int i = 0; i < left.Count; i++)
                    if (!ReferenceEquals(left[i], right[i]) && ZoneCardHash.Of(left[i]) != ZoneCardHash.Of(right[i]))
                        return false;
                return true;
            }
        }

        /// <summary>
        /// 【WM045】洗混呈现：**先原地成为卡背 → 匿名卡背在区域内聚拢 → 分散到新槽位**。
        ///
        /// 起点＝`PendingCovertShuffle.From`（洗混前的视觉槽位，快照应用前抓的），
        /// 终点＝权威快照当前布局（`Applied.Zones` → 节点当前位置）。
        /// 全程只用匿名卡背与坐标：`GhostCard.Create(null, false)` 不带卡图、不带 `SourceStableKey`，
        /// 双方都无法从动画里还原"原牌去了哪个槽位"（沿用服务端"只公布组与张数"的披露边界）。
        /// </summary>
        private bool PlayCovertShuffle(PendingCovertShuffle pending)
        {
            var shuffle = pending.Snap;
            var cards = new List<(CardUI Ui, Vector2 From, Vector2 To)>();
            foreach (var card in _snapshotQueue.Applied.Zones)
            {
                if (!SnapshotFilter.IsAreaCovert(card)) continue;
                if (card.ZoneDetailId != shuffle.AreaUid || card.ControllerId != shuffle.ControllerId) continue;
                if (!pending.From.TryGetValue(card.Uid, out var from)) continue;
                if (FindUiByKey(card.Uid) is not CardUI ui || !GodotObject.IsInstanceValid(ui)) continue;
                cards.Add((ui, from, ui.GlobalPosition));
            }
            // 数量不符（快照又变了/节点缺失）⇒ 放弃本次匿名动画，但**必须把藏起来的节点放回来**，
            // 否则这组卡会一直隐身（比"没播动画"严重得多）。
            if (cards.Count != shuffle.Count)
            {
                foreach (var uid in pending.From.Keys)
                    if (FindUiByKey(uid) is CardUI ui && GodotObject.IsInstanceValid(ui)) ui.Show();
                return false;
            }

            var center = cards.Aggregate(Vector2.Zero, (sum, c) => sum + c.From) / cards.Count;
            center += new Vector2(0, -24);
            var layer = EnsureFlyLayer();
            foreach (var (card, from, to) in cards)
            {
                // 只用匿名卡背与落点坐标。卡背在聚拢后散回权威快照提供的布局。
                var ghost = GhostCard.Create(null, false);
                card.Hide();
                layer.AddChild(ghost);
                ghost.GlobalPosition = from;   // 洗混**前**的槽位：聚拢从这里起飞
                _publicMoveGhosts.Add(ghost);
                void Restore()
                {
                    _publicMoveGhosts.Remove(ghost);
                    if (GodotObject.IsInstanceValid(ghost)) ghost.QueueFree();
                    if (GodotObject.IsInstanceValid(card)) card.Show();
                }
                void Scatter()
                {
                    if (!layer.Adopt(ghost, center, to, false, false, duration: 0.24f, onLanded: Restore))
                        Restore();
                }
                if (!layer.Adopt(ghost, from, center, false, false, duration: 0.24f,
                        keepOnLand: true, onLanded: Scatter))
                    Scatter();
            }
            return _publicMoveGhosts.Count > 0;
        }

        internal readonly record struct PreparedFrame(GameSnapshot Previous, GameSnapshot Next,
            List<RenderCommand> Commands, bool Animate)
        {
            internal bool Matches(GameSnapshot previous, GameSnapshot next) =>
                Commands != null && ReferenceEquals(Previous, previous) && ReferenceEquals(Next, next);
        }

        private PreparedFrame _preparedFrame;

        // Pure comparison only. Pose capture, choices, sounds and node updates
        // must all use the snapshot that actually leaves the coalescing queue.
        private PreparedFrame PrepareFrame(GameSnapshot prev, GameSnapshot next)
        {
            var cmds = _snapshotDiff.Compare(prev, next);
            bool structural = false;
            foreach (var c in cmds)
            {
                if (c == null) continue;
                if (c.Kind == Script.Net.RenderCommand.CmdKind.AddCard
                    || c.Kind == Script.Net.RenderCommand.CmdKind.RemoveCard
                    || c.Kind == Script.Net.RenderCommand.CmdKind.MoveCard)
                {
                    structural = true;
                    break;
                }
            }

            // 【2026-11-03·M0】同区"视觉状态变化"也必须抓起点。
            // 暗藏翻面 / 横置 / 背面封印在 `SnapshotDiff` 里都只是 `UpdateCard`（不是结构变化），
            // 若不在这里补一道，就会出现两个已确认的缺陷：
            //  · 原地翻面（效果把 IsCovert 置反、不换区）完全没有动画；
            //  · 横置后视觉宽 140→196 引起整排重排，同排其它卡瞬移（缺口⑦）。
            // 判据只认这三个字段，避免"无变化也抖"：`MinDistance` / `ShouldAnimate` 仍会兜底。
            bool visualChanged = !structural && HasVisualStateChange(prev, next);

            // 【2026-11-04·M2】牌库进出：
            //  ① 先把"本份回到牌库"的旧节点交给飞行层（必须在 ApplySnapshot 之前，一进去就 ClearAllUI）；
            //  ② 再抓起点，并给"上一份还在牌库"的卡补一条牌库位姿态 ⇒ 抽牌从牌堆起飞。
            // 首份快照没有本视角的前态。不能从切换前仍在界面上的节点捕获动作起点。
            bool animate = prev != null && (structural || visualChanged);
            return new PreparedFrame(prev, next, cmds, animate);
        }

        private void PumpSnapshotQueue(double delta)
        {
#if !UWPRO_WEB_RELEASE
            using var timing = new StackTiming("radio.pump");
#endif
            // 保留终态节点的布局，等飞行卡走完公开路径再展示终态。
            if (_publicMoveGhosts.Count > 0)
            {
                // 【诊断·2026-12-05】只在"确实有快照在等"时打，避免每帧刷屏：
                // 这条早退排在冷却之前 ⇒ 幽灵不清，冷却也不递减，队列会被**永久**冻住。
                if (AnimLogEnabled && _snapshotQueue.HasPending)
                    GD.Print($"[动画][泵] ⛔ 公开移动幽灵 {_publicMoveGhosts.Count} 个未清 ⇒ 本帧不出队");
                return;
            }
            // 【2026-11-06·A7】飞行冷却：本帧不出队。
            //
            // 为什么必须要有这一道（真机取证，`--wp-animlog`）：
            //  服务端一次操作会**连推两份快照**（意图 ack + 结算收尾）。队列逐帧消化，
            //  而 `Godot` 的 `_Process` 是**父先子后** ⇒ 快照 A 让卡回跳到起点后，
            //  下一帧 `ArenaOl._Process` 先跑、立刻用快照 B 的 `ClearAllUI` 把节点销毁，
            //  `CardUI._Process` 一次都没轮到。真机日志直接抓到：
            //     [追踪开始] uid=inst_82 起点=(890,837) 终点=(787,837) dist=103.3
            //     [追踪中断] uid=inst_82 剩余帧=60 序列=[]        ← 0 帧！横幅都来不及画
            //
            //  更糟的是 `CaptureSnapshotPositions` 在 B 应用时已经读不到那张卡（`_cardUIMap` 被清空），
            //  起点只能退回账本里的**静止位** ⇒ `dist=0` ⇒ B 自己也飞不起来。
            //  于是整条换区动画在真机上是"零帧"，而单元测试里手动 `PumpCardUi` 却是绿的。
            //
            // 冷却只在**上一份确实产生了飞行**时才设（见下面 `AnyCardFlying()`）：
            // 纯数值更新（伤害/势力角标）不飞行 ⇒ 不冷却，同步延迟为零。
            if (WaitForSnapshotFlight(ref _snapshotCooldownFrames, ref _flightCooldownAge, delta,
                    _snapshotQueue.Applied?.Stack?.Count ?? 0)) return;

            // 交互锁和选择窗口仍优先于快照应用。
            bool localBusy = _activateDragSource != null
                             || _activationTargetActive
                             || _activationSelectionBusy
                             || _noticeWindowOpen;
            if (localBusy)
            {
                _snapshotDeferTimer += delta;
                _snapshotQueue.IsDeferred = _snapshotDeferTimer < SnapshotMaxDeferSeconds;
            }
            else
            {
                _snapshotDeferTimer = 0;
                _snapshotQueue.IsDeferred = false;
            }

            // 【2026-10-27·遏制分配】它不受 `SnapshotMaxDeferSeconds` 上限约束：
            // 决策期间任何一次强制重建都会把地区高亮/角标洗掉（实测：窗口刚开就连续重建、玩家点不动）。
            if (_allocRequest != null)
            {
                _snapshotDeferTimer = 0;
                _snapshotQueue.IsDeferred = true;
            }

#if GODOT_WEB
            // Yield at most once for a burst. If a newer snapshot replaces this one,
            // recompute on the next tick rather than repeatedly delaying the UI.
            if (_preparedFrame.Commands == null && !_snapshotQueue.IsDeferred && _snapshotQueue.HasPending &&
                _snapshotQueue.Applied != null && _choicesAwaitingPresentation.Count == 0 &&
                _snapshotQueue.Latest.PendingInput == null &&
                (LocalMatchLauncher.Instance?.ReservePresentationFrame() == true ||
                 (GameInitializer.ProjectedThisFrame &&
                    (_uiFades.Count > 0 || (_flyLayer != null && IsInstanceValid(_flyLayer) && _flyLayer.ActiveCount > 0)
                        || AnyCardFlying()))))
            {
                _preparedFrame = PrepareFrame(_snapshotQueue.Applied, _snapshotQueue.Latest);
#if !UWPRO_WEB_RELEASE
                if (WebPerfParams.FrameAudit) WebDiagnostics.Mark("radio.prepare");
#endif
                return;
            }
#endif
            if (!_snapshotQueue.TryDequeue(out var prev, out var next)) return;
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using var uiAudit = new FrameAuditSpan("audit.ui");
#endif
            WebDiagnostics.Mark("ui.dequeue", $"stack={next.Stack?.Count}");

            // 【诊断·2026-12-05】结附动画红项取证：要回答的是"结附那一帧到底应用了几次、
            // 有没有被后续快照合并掉"。`prev==null` ＝ 首次应用（规划器无账本 ⇒ 必然没有 AttachHide）。
            if (AnimLogEnabled)
                GD.Print($"[动画][出队] 入队累计={_snapshotQueue.EnqueueCount} 合并丢弃={_snapshotQueue.CoalescedCount}"
                    + $" 基准={(prev == null ? "空(首帧)" : "有")}");

            if (!_matchResultShown && _matchSounds.Choose(prev, next, includePhase: !EnablePhaseBanner) is string cue)
                GameSfx.Play(cue);

            // 【2026-10-21】先算差异：只有**结构变化**（增/删/换区）才播位移动画。
            // 否则每份快照都整桌重建，即使内容没变也会让所有卡"抖一下"（旧位==新位时位移为 0，
            // 靠 `CardMoveAnim.MinDistance` 也能过滤，但先生成字典再逐张比对是纯浪费）。
            var plan = _preparedFrame.Matches(prev, next) ? _preparedFrame : PrepareFrame(prev, next);
            _preparedFrame = default;
            var cmds = plan.Commands;
            bool animate = plan.Animate;
            var publicMoves = CapturePublicMoves(prev, next);
            var taskArrivals = CaptureTaskArrivals(prev, next);
            var deckRepositions = NewDeckRepositions(prev, next);
            if (prev != null && next.CovertShuffles != null)
            {
                long previousShuffle = prev.CovertShuffles?.LastOrDefault()?.Seq ?? 0;
                foreach (var shuffle in next.CovertShuffles)
                {
                    if (shuffle.Seq <= previousShuffle) continue;
                    // 【WM045·2026-12-08】洗混前的**旧视觉槽位**必须在 `ApplySnapshot` 之前抓：
                    // 那一刻节点还停在上一次的排列上，之后整套卡片层会被重建成洗后的新排列。
                    var pending = new PendingCovertShuffle { Snap = shuffle };
                    foreach (var card in next.Zones)
                    {
                        if (!SnapshotFilter.IsAreaCovert(card)) continue;
                        if (card.ZoneDetailId != shuffle.AreaUid || card.ControllerId != shuffle.ControllerId) continue;
                        if (_cardUIMap.TryGetValue(card.Uid, out var ui) && ui != null
                            && GodotObject.IsInstanceValid(ui))
                            pending.From[card.Uid] = ui.GlobalPosition;
                    }
                    _covertShuffles.Enqueue(pending);
                }
            }
            var movedUids = new HashSet<string>();
            foreach (var path in publicMoves) movedUids.Add(path.Uid);
            var stackLandings = CaptureStackLandings(prev, next, movedUids);
            foreach (var task in taskArrivals) movedUids.Add(task.SourceUid);
            foreach (var landing in stackLandings) movedUids.Add(landing.Destination.Uid);

            // 【2026-11-06·A1】内容**零变化**（diff 为空）⇒ 不重建卡片层，只刷外观。
            // 原实现每份快照都 `ClearAllUI` 整桌重建；而服务端每个意图推一份快照、结算收尾再推一份，
            // 一次换区飞行约 1 秒 ⇒ 正在飞的节点几乎必然被销毁重建，肉眼就是"抽牌原地刷新"。
            // 判据刻意用"diff 为空"而不是"非结构且非视觉变化"：后者包含 `UpdateCard`（伤害/势力等角标文字变了），
            // 卡面必须重画，绝不能跳过。
            //
            // 🔴 【2026-11-06·A6】**必须再加 `!animate`**：`SnapshotDiff` 不认 `ControllerId`
            // （它的 `Moved/Changed` 都不比这个字段，属公共契约，不动），于是"同地区内夺控"
            // （`Zone`/`ZoneOwnerId`/`ZoneDetailId` 全不变、只有 `ControllerId` 1↔2）产出的 `cmds` 为空，
            // 而 `CardVisualChange` 认它 ⇒ `animate=true`。这里若只判 `cmds.Count==0` 就提前返回，
            // 那张卡会**一直留在原来的半边**（用户报的"同地区内夺控 UI 没刷新、角色不在正确争夺区"）。
            // 判据写成 `!animate` 而不是把 `ControllerId` 塞进 `SnapshotDiff.Moved`：前者保持
            // "diff 为空但视觉变了"这一整类（翻面/横置/结附）都走同一条门禁，不会有第二套口径。
            //
            // 🔴 【7-1·第二批】还必须加 `!AreaSetChanged()`：地区**槽位**（`AreaManager` 注册表）
            // 不在 `ZoneManager` 的桶里 ⇒ 它的增删**不产生任何 `cmds`**，也不进 `CardVisualChange`。
            // 开局地区是分批注册的（实测：第一次快照只见 3 个、最终 6 个），于是第 4~6 个地区
            // 永远画不出来（要等某次玩家卡 diff 顺手重建才补上，表现为"打着打着突然冒出两个地区"）。
            // 这是 A1 与"地区不走 diff"两条既有设计的组合缺陷，由 `PartialRebuildTests` 的
            // 节点指纹抓到（分区版 3 个槽位 vs 全量版 6 个）。
            if (!animate && publicMoves.Count == 0 && taskArrivals.Count == 0 && stackLandings.Count == 0 && _covertShuffles.Count == 0
                && (cmds.Count == 0 || StackOnlyChange(prev, next, cmds))
                && _cardUIMap.Count > 0 && !ForceNextRebuildForTest && !AreaSetChanged(next))
            {
                if (AnimLogEnabled) GD.Print("[动画][快照] 零变化 ⇒ 只刷外观，卡片节点不动（不打断飞行）");
                // 诊断计数必须与本份快照对齐（否则会残留上一份的"抽牌起飞 N 张"，把日志读错）
                _lastDrawOrigins = 0;
                _lastHostReveals = 0;
                _lastAttachHides = 0;
                _lastStackOuts = 0;
                _lastStackIns = 0;
                _lastDeckReturns = 0;
                _lastTransitions = 0;
                _lastZoneChanges = 0;
                _lastMovedCards = 0;   // 本路径不重建卡片层，位移计数必须是 0（否则会带上一份的值）
                RefreshStackUI();
                if (cmds.Count != 0)
                {
                    RefreshAreaMarks();
                    RouteRenderCommands(cmds);
                }
                ApplySnapshotChrome(next);
                // 🔴 【2026-11-12 用户实测·批5 第 3 条】零变化也必须**对账本地预测**。
                //
                // 这条捷径的判据是"服务端权威状态一个字都没变 ⇒ 卡片节点不用重建"，与"玩家刚才那手打出
                // 有没有被接受"是两件事：`PlayCard` 被**中止**时（忠诚不足 / 目标组合非法）服务端只推一份
                // **零变化**快照（卡没进堆栈、没进墓地 ⇒ `SnapshotDiff.Diff` 为空），走的就是这条捷径。
                // 旧实现直接 `return`，`SyncLocalPresentations()` 一次都不跑 ⇒
                //   · 手牌那张卡被 `BeginLocalPresentation` 藏掉了，没人恢复；
                //   · 落点上那张预测卡没人回收；
                //   ⇒ 用户看到"卡永远卡在手牌区外面"，而切视角（`forceAll` 全量重建 + `ClearLocalPresentations`）
                //     立刻正常 —— 这正是"纯客户端表现层残留"的典型指纹。
                // 对账本身是幂等的、且只在 `_localPresentations` 非空时做事，零变化路径上不产生任何重建。
                SyncLocalPresentations();
                PlayDeckRepositions(deckRepositions);
                WebDiagnostics.Mark("ui.unchanged");
                _snapshotQueue.MarkApplied(next);
                return;
            }

            // 飞出与入场共用接管节点之前的迁移结果。
            var transitions = animate ? PlanTransitions(next) : null;
            if (animate) AdoptFlyOutCards(prev, next, movedUids, transitions);
            if (animate) PlayRemovedCards(prev, next);
            var poses = animate ? CaptureSnapshotPositions() : null;
            AddOriginPoses(poses, prev, next, transitions);
            if (poses != null)
            {
                foreach (string uid in movedUids) poses.Remove(uid);
                foreach (var task in taskArrivals) poses.Remove(task.AreaUid);
                // 洗混使用匿名卡背。普通逐卡移动不能再按 UID 从旧位置飞到新位置。
                foreach (var shuffle in _covertShuffles)
                    foreach (string uid in shuffle.From.Keys) poses.Remove(uid);
            }
            var flips = prev == null ? null : CaptureActiveFlips();

            var priorSlots = taskArrivals.Count == 0 ? null : CaptureAreaRects();
            WebDiagnostics.Mark("ui.rebuild");
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            var rebuildAudit = new FrameAuditSpan("audit.rebuild");
#endif
            ApplySnapshot(next, poses);
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            rebuildAudit.Dispose();
#endif
            WebDiagnostics.Mark("ui.rebuilt");
            _stackFlightDepartures.Clear();
            PlayStackLandings(stackLandings);
            _lastStackOuts += stackLandings.Count;
            PlayTaskArrivals(taskArrivals, priorSlots);
            PlayDeckRepositions(deckRepositions);
            ForceNextRebuildForTest = false;   // 【7-1】一次性钩子，用掉即清
            RestoreRebuiltFlips(next, flips);
            // 【闪烁·2026-11-22】"翻面再翻面"必须在这里起步：它**不换面**（净朝向不变），
            // `CardMoveAnim.ShouldFlip` 永远判不出来；靠 `FaceFlipCount` 的增量识别"翻过两次"。
            PlayFlickerAnims(prev, next);
            PlayPublicMoves(publicMoves);
            RouteRenderCommands(cmds);
            // 【WM045·2026-12-08】洗混：本份快照已经把节点重建成**洗后的新排列**。在匿名动画播出前
            // 先把这组节点藏起来，双方就不会看到"原节点提前移动到新位置"（用户报障的根因）。
            // 只藏"本组"（地区＋控制者＋暗藏），其它控制者的单卡照旧可见；等散开落地后由动画自己 Show 回来。
            FreezeCovertShuffleNodes();
            _snapshotQueue.MarkApplied(next);
            RecordCovertShuffleAppliedVisibility();
            WebDiagnostics.Mark("ui.applied", $"stackIn={_lastStackIns} stackOut={_lastStackOuts} flights={_flyLayer?.ActiveCount ?? 0}");
            WebArenaOpening.OnFirstSnapshot();

            // 【2026-11-06·A7】本份把卡放进了飞行态 ⇒ 先让这一段动画渲染出来，
            // 再消化队列里的下一份（否则下一帧就会 `ClearAllUI` 把这些节点连同动画一起销毁）。
            if (AnyCardFlying())
            {
                _snapshotCooldownFrames = SnapshotFlyingCooldownFrames;
                if (AnimLogEnabled)
                    GD.Print($"[动画][冷却] 本份产生飞行 ⇒ 暂停消费 {SnapshotFlyingCooldownFrames} 帧");
            }
        }

        private Dictionary<string, (CardUI Node, CardUI.FlipPlayback Playback)> CaptureActiveFlips()
        {
            Dictionary<string, (CardUI, CardUI.FlipPlayback)> result = null;
            foreach (var (uid, node) in _cardUIMap)
                if (node is CardUI card && GodotObject.IsInstanceValid(card) && card.Instance?.IsHidden != true
                    && card.CaptureFlipPlayback() is { } playback)
                    (result ??= new()).Add(uid, (card, playback));
            return result;
        }

        private void RestoreRebuiltFlips(GameSnapshot next,
            Dictionary<string, (CardUI Node, CardUI.FlipPlayback Playback)> flips)
        {
            if (flips == null || flips.Count == 0 || next?.Zones == null) return;
            foreach (var projected in next.Zones)
            {
                if (projected == null || projected.IsHidden || string.IsNullOrEmpty(projected.Uid)
                    || !flips.TryGetValue(projected.Uid, out var old)) continue;
                if (_cardUIMap.TryGetValue(projected.Uid, out var node) && node is CardUI card
                    && !ReferenceEquals(card, old.Node) && GodotObject.IsInstanceValid(card)
                    && card.Instance?.IsHidden != true)
                    card.RestoreFlipPlayback(old.Playback);
            }
        }

        /// <summary>
        /// 【闪烁·2026-11-22】把"净朝向没变、但中间翻过面"的卡播成**翻面再翻面**。
        ///
        /// 用户口径：「闪烁缺少 UI 动画表现，动画上需要被闪烁的卡翻面再翻面（现身和潜伏都已经有动画表现），
        /// **不能因为卡前后状态是一致的自动省略中间态动画**」。
        ///
        /// 判据＝`ZoneCardRef.FaceFlipCount` 的**增量**（服务端 `CardInstance.SetCovert` 每次真翻面 +1）：
        ///  · 增量 2（成对）⇒ 一次闪烁：正面→背面→正面，两段都播；
        ///  · 增量 1 ⇒ 普通换面，由 `CardMoveAnim.ApplyAll` 的 `ShouldFlip` 照旧负责，这里不碰；
        ///  · 增量 3 及以上 ⇒ 闪烁 + 一次真翻面，余数交给普通翻面（按对数播闪烁）。
        ///
        /// 为什么不用 `IsCovert` 前后比对：`Flicker` 在一个结算内潜伏＋现身，两份快照的 `IsCovert`
        /// 完全相同 ⇒ 那条判据得到"没变化"，这正是当初"闪烁完全没有动画"的根因。
        /// 位置：必须在 `ApplySnapshot` **之后**（`_cardUIMap` 里才是本份快照的节点）。
        /// </summary>
        private void PlayFlickerAnims(GameSnapshot prev, GameSnapshot next)
        {
            if (prev?.Zones == null || next?.Zones == null) return;
            // 两次翻面才构成一次闪烁。普通快照无需为所有牌建立索引。
            if (!next.Zones.Exists(static card => card is { IsHidden: false, FaceFlipCount: >= 2 })) return;
            var prevByUid = new Dictionary<string, Script.Net.ZoneCardRef>(prev.Zones.Count);
            foreach (var c in prev.Zones)
                if (c != null && !string.IsNullOrEmpty(c.Uid)) prevByUid[c.Uid] = c;

            foreach (var c in next.Zones)
            {
                if (c == null || string.IsNullOrEmpty(c.Uid)) continue;
                if (!prevByUid.TryGetValue(c.Uid, out var p) || p.IsHidden || c.IsHidden) continue;
                // 判据抽在 `CardFlipAnim.FlickerPlays`（纯函数，headless 可测；真值表 0/1/2/3/4 见那边注释）。
                int pairs = CardFlipAnim.FlickerPlays(p.FaceFlipCount, c.FaceFlipCount);
                if (pairs <= 0) continue;
                if (!_cardUIMap.TryGetValue(c.Uid, out var node) || node is not CardUI cui) continue;
                if (!GodotObject.IsInstanceValid(cui) || cui.Instance?.IsHidden == true) continue;
                bool faceUpNow = cui.IsFaceUp;   // 权威面（节点由本份快照重建，已对齐）
                if (!faceUpNow && !CardFaceRule.IsFaceUp(p, _viewSeat)) continue;
                for (int i = 0; i < pairs; i++) cui.BeginFlicker(faceUpNow);
                if (AnimLogEnabled)
                    GD.Print($"[动画][闪烁] {cui.Instance?.PlayerTemplate?.CardName ?? c.Uid}："
                           + $"翻面计数 {p.FaceFlipCount}→{c.FaceFlipCount} ⇒ 播 {pairs} 次「翻面再翻面」");
            }
        }

        /// <summary>
        /// 【2026-11-06·A7】当前是否有卡处于"换区飞行"状态（`CardMoveAnim` 已抬层、正在插值）。
        /// 判据用 `MoveZApplied` 而不是"位置≠目标位"：后者会把悬停偏移、拖拽回弹也算进来，
        /// 那些本来就不该阻止快照应用。
        /// </summary>
        private bool AnyCardFlying()
        {
            foreach (var kv in _cardUIMap)
                if (kv.Value is CardUI c && c.MoveZApplied && GodotObject.IsInstanceValid(c)) return true;
            foreach (var kv in _councilCardUIMap)
                if (kv.Value is CouncilCardUI c && c.MoveZApplied && GodotObject.IsInstanceValid(c)) return true;
            foreach (var kv in _graveyardCardUIMap)
                if (kv.Value is CardUI c && c.MoveZApplied && GodotObject.IsInstanceValid(c)) return true;
            return false;
        }

        /// <summary>
        /// 【2026-11-03·M0】两份快照之间是否存在"会改变视觉"的**同区**状态变化。
        ///
        /// 只认这些字段，且都是"卡还在原区、但看起来不一样了"的情形：
        ///  · `IsCovert`         —— 暗藏 / 现身 ⇒ 正反面（原地翻面动画的唯一触发源）；
        ///  · `IsTapped`         —— 横置 / 重置 ⇒ 视觉宽 140→196 ⇒ 整排重新平铺（缺口⑦）；
        ///  · `IsSealedFaceDown` —— JC119 背面封印 ⇒ 正面/背面（视角相关）；
        ///  · `IsAttached`/`IsSeal` —— 结附 / 解除、封印 / 揭露 ⇒ cat-2 的折叠态变化（角标 ↔ 场上的卡）。
        ///    后两条不加的话，"卡从宿主体内展开出来"在 `SnapshotDiff` 里只是一条 `UpdateCard`，
        ///    `structural=false` ⇒ 连起点都不会抓，规划器给出的宿主起点也没人用。
        ///
        /// **为什么不给 `RenderCommand` 加"变了哪个字段"的标记**：那会动 `SnapshotDiff` 的公共契约
        /// 与既有测试；而这里逐 UID 比对的量级是 O(卡数)，每份快照一次，可忽略。
        /// 引用同一个 `ZoneCardRef` 实例时直接跳过（无变化快照占多数）。
        /// </summary>
        private readonly Script.Net.SnapshotDiff.Workspace _snapshotDiff = new();

        private static bool HasVisualStateChange(GameSnapshot prev, GameSnapshot next)
            => CardVisualChange.HasChange(prev?.Zones, next?.Zones);

        /// <summary>
        /// 表现层事件源：把"前后快照差异"路由给表现层。
        /// 当前实现为最小形态——分类计数 + 摘要（供调试/观测），并作为后续动画系统的接入点：
        /// 将来在此把 AddCard/MoveCard/UpdateCard/StackPush|Pop/PhaseChange/PlayerUpdate 映射为动画即可，
        /// 无需改动快照链路与规则层。
        /// </summary>
        private void RouteRenderCommands(List<Script.Net.RenderCommand> cmds)
        {
            if (cmds == null || cmds.Count == 0) return;

            int add = 0, remove = 0, move = 0, update = 0, stack = 0, player = 0, phase = 0;
            foreach (var c in cmds)
            {
                if (c == null) continue;
                switch (c.Kind)
                {
                    case Script.Net.RenderCommand.CmdKind.AddCard: add++; break;
                    case Script.Net.RenderCommand.CmdKind.RemoveCard: remove++; break;
                    case Script.Net.RenderCommand.CmdKind.MoveCard: move++; break;
                    case Script.Net.RenderCommand.CmdKind.UpdateCard: update++; break;
                    case Script.Net.RenderCommand.CmdKind.StackPush:
                    case Script.Net.RenderCommand.CmdKind.StackPop: stack++; break;
                    case Script.Net.RenderCommand.CmdKind.PlayerUpdate: player++; break;
                    case Script.Net.RenderCommand.CmdKind.PhaseChange: phase++; break;
                }
            }

            LastPresentationSummary =
                $"add={add} remove={remove} move={move} update={update} stack={stack} player={player} phase={phase}";
            if (VerbosePresentation)
                GD.Print($"[ArenaOl][表现] 快照差异 {cmds.Count} 条：{LastPresentationSummary}");
        }

        /// <summary>尝试在点击处起手激活拖拽：命中己方争夺区「可发动」角色卡才成立。
        /// 与单机一致：只用该卡首个 CharacterActivated/AttachmentActivated 能力；必须落到合法目标才发动（本轮不做无目标增强）。</summary>
        private bool TryBeginOnlineActivateDragAt(Vector2 globalPos)
        {
            if (_activationSelectionBusy || _noticeWindowOpen || _activationTargetActive || _activateDragSource != null) return false;

            var hit = PickFieldCardAt(globalPos);
            if (hit?.Instance == null) return false;
            var inst = hit.Instance;
            if (inst.CurrentZone != CardZone.AreaZone) return false;
            if (inst.IsCovert || inst.IsAttached) return false;   // 暗藏现身 / 附属激活各有双击链路，不在此争抢
            if (inst.ControllerId != _viewSeat) return false; // 输入隔离

            var ability = ResolveOnlineDragAbility(inst);
            if (ability == null) return false;

            // 【2026-11-03 修复·JC024】**"不需要选目标"的能力绝不走拖拽**（结构性判断）。
            //
            // 拖拽是"把卡拖到目标上"的手势：对无目标能力它永远只能是"按下→松手→取消"，
            // 而 `_Input` 会 `AcceptEvent()` 吞掉这次左键 ⇒ `CardUI` 永远收不到双击
            // （用户日志实证：`激活拖拽起手 … 合法目标=0` 连刷几十次、随后没有一次双击）。
            // 放行给 GUI：双击链路（`OnAttachmentDoubleClicked`）自己会再判一次门禁。
            //
            // 🔴 为什么**不**用"当前合法目标数 == 0"当门禁：候选数取决于服务端投影是否下发
            // `AbilityTargets`，服务端/客户端构建不一致（测试服未同步、灰度）时会**假性为 0**，
            // 拿它挡拖拽会把**正常可拖拽的卡**一起挡掉 ⇒ "拖拽失效"（用户明确要求不得出现）。
            // 目标数只决定"拖起来有没有落点"，不决定"这条能力该不该用拖拽表达"。
            if (ability.Target == null || !ability.Target.NeedsSelection || ability.Target.Kind == TargetKind.None)
            {
                GD.Print($"[ArenaOl] 激活拖拽不起手（能力不需要选目标 → 交双击）: {inst.PlayerTemplate?.CardName} 能力={ability.EffectId}");
                return false;
            }
            if (ability.Target.Optional && TargetZonePool.IsZonePileSpec(ability.Target)) return false;

            var legalTargets = ComputeLegalCardTargetUids(inst, ability);

            // 与单机 CardDragController.TryBeginActivateDragAt 同源门禁：优先权 + 费用 + 生效区 + 行动窗口 + 有合法目标
            // 【P2】改为"服务端投影优先 + 同一规则函数兜底"，客户端不再自行拼输入
            var cardMgr = _matchClient?.ClientCardManager;
            var turn = _matchClient?.ClientTurnManager;
            var player = _matchClient?.ClientPlayerManager;
            if (cardMgr == null || turn == null || player == null) return false;
            if (!IsActivatableForClient(inst)) return false;

            _activateDragSource = hit;
            _activateDragAbility = ability;
            _activateLeftSource = false;   // 【JC108】新一次拖拽：重置"是否离开过来源卡"
            _activateLegalUids.Clear();
            foreach (var u in legalTargets) _activateLegalUids.Add(u);   // 上面已算过（同一份判定）
            _activationSelectionBusy = true;   // 拖拽期间本地模态：禁止让过/结束回合/重复起手

            if (_arrowLayer != null && _stackArrowScene != null)
            {
                _activateArrow = _stackArrowScene.Instantiate<StackArrow>();
                _activateArrow.SetBendSeat(_actingSeat);
                _arrowLayer.AddChild(_activateArrow);
            }
            UpdateOnlineActivateDrag(globalPos);
            GD.Print($"[ArenaOl] 激活拖拽起手: {inst.PlayerTemplate?.CardName} 能力={ability.EffectId} 合法目标={_activateLegalUids.Count}");
            return true;
        }

        /// <summary>拖拽中：箭头从源卡视觉中心指向鼠标，并按合法目标集合刷新高亮。</summary>
        private void UpdateOnlineActivateDrag(Vector2 globalPos)
        {
            if (_activateDragSource == null) return;
            if (_activateArrow != null && GodotObject.IsInstanceValid(_activateArrow))
                _activateArrow.SetPoints(_activateDragSource.GetVisualGlobalRect().GetCenter(), globalPos);

            // 【2026-10·JC108】记录"鼠标确实离开过来源卡"（区分"拖回自身＝指定自身"与"原地单击＝取消"）
            if (!_activateLeftSource && !_activateDragSource.GetVisualGlobalRect().HasPoint(globalPos))
                _activateLeftSource = true;

            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                bool legal = _activateLegalUids.Contains(ui.Instance.UID);
                ui.SetTargetHighlight(legal);
                if (legal && !_activateHighlighted.Contains(ui)) _activateHighlighted.Add(ui);
            }
        }

        /// <summary>放手：落点为合法目标则上行 ActivateAbility(sourceUid, effectId, targetUid)；否则取消（与单机 EndActivateDrag 一致）。
        /// 【2026-10 用户口径·JC108】落点是**来源卡自身**时不再一律取消：该能力声明"目标含自身"
        /// （候选集合 `_activateLegalUids` 由 `ComputeLegalCardTargetUids` 按 `CanTargetSelf` 算出，含自身）
        /// 且本次确实拖动过 ⇒ 以自身为目标上行（服务端权威复检）。原地单击仍按取消处理。</summary>
        private void EndOnlineActivateDrag(Vector2 globalPos)
        {
            var src = _activateDragSource;
            var ab = _activateDragAbility;
            string targetUid = PickLegalTargetAt(globalPos);
            bool dragged = _activateLeftSource;
            bool isSelf = src?.Instance != null && targetUid == src.Instance.UID;
            bool ok = src?.Instance != null && ab != null
                      && !string.IsNullOrEmpty(targetUid) && (targetUid != src.Instance.UID || (isSelf && dragged));
            var source = src?.Instance;
            CancelOnlineActivateDrag();

            if (!ok || _matchClient == null)
            {
                GD.Print("[ArenaOl] 激活拖拽取消（落点非合法目标）");
                return;
            }
            SendActivation(source, ab, targetUid);
        }

        /// <summary>清理激活拖拽：清高亮、释放箭头、复位状态与本地模态锁。</summary>
        private void CancelOnlineActivateDrag()
        {
            foreach (var ui in _activateHighlighted)
                if (ui != null && GodotObject.IsInstanceValid(ui)) ui.SetTargetHighlight(false);
            _activateHighlighted.Clear();
            if (_activateArrow != null && GodotObject.IsInstanceValid(_activateArrow)) _activateArrow.QueueFree();
            _activateArrow = null;
            _activateDragSource = null;
            _activateDragAbility = null;
            _activateLeftSource = false;
            _activateLegalUids.Clear();
            _activationSelectionBusy = false;
        }

        /// <summary>源卡首个角色/附属激活能力（**模板 ∪ 运行期授予**，与单机 `CardDragController.GetActivatingAbility` 同源）。</summary>
        private static EffectData GetFirstOnlineActivateAbility(CardInstance inst)
            => ActivateEligibility.GetFirstActivateAbility(inst);

        /// <summary>
        /// 【2026-09 修复·JC019 宿主无法拖拽】解析"本次拖拽要发动的能力"：
        ///  ① 本地判定优先（单机/宿主进程：`GetAllActivateAbilities` 含运行期授予）——
        ///     与单机同款：**恰好 1 条能力 ＋ 需选场上卡目标**（多能力走双击菜单、无目标/自指走双击直接发动、
        ///     玩家/地区目标不走卡拖拽），否则返回 null（**不吞左键**）；
        ///  ② 本地判定不成立时，退回**服务端投影**（`GameViewSnap.ActivationAbilities`）：
        ///     纯客户端拿不到服务端的"运行期授予"表（JC019 授予宿主的能力）⇒ 本地能力数是 0，
        ///     此时必须按服务端下发的"可否拖拽 + EffectId"起手，否则该效果在联机下**永远无法拖拽**。
        ///     为目标判定安全，本条要求服务端**同时**下发了该能力的合法目标条目（`AbilityTargets`），
        ///     否则 fail-closed 返回 null（不自行放宽目标限制）。
        ///  ③【2026-11·JC024】投影命中后**再用本地模板复检**：本地已知该 `EffectId` 的能力
        ///     "本来就不该拖拽"（不需要目标 / 双击激活 / 玩家或地区目标）⇒ 仍返回 null。
        ///     交互分工是端侧事实，不该被服务端构建版本决定。
        /// </summary>
        private EffectData ResolveOnlineDragAbility(CardInstance inst)
            // 【2026-11·JC024】解析逻辑收口到 `ActivateEligibility.ResolveProjectedDragAbility`
            // （本地判定 → 服务端投影 → **本地模板复检**），View 与测试共用同一实现。
            // 旧实现在这里内联两段，缺第三段"复检"：旧服务端会给**不需要目标**的能力下发
            // `Draggable=true` ⇒ 客户端吞掉左键起拖 → 无落点取消 ⇒ 双击到不了卡 UI（JC024 无法发动）。
            => ActivateEligibility.ResolveProjectedDragAbility(inst, ClientLegalityView);

        /// <summary>
        /// 某张**本地手牌**在当前蒙版下是否允许被拖起（对齐单机 `CardDragController.IsDraggableUnderMask`）：
        ///  - 派遣暗藏：复用规则层同一静态函数 `DeployCovertEligibility.IsEligible`（非角色卡 / 带【公开】/ 被全局封锁 → 不可拖起）；
        ///  - 建立资产：复用 `EstablishAssetEligibility.IsEligible`（带【非资产】→ 不可拖起，与服务端第 4.1 步同判据）；
        ///  - 无蒙版：均可拖起。
        /// 注：动作内的阶段/行动权/次数校验不在客户端复刻，非法操作仍由服务端拒绝并回执提示。
        /// 【P1】全局封锁秘密派遣（JC068-B）由快照投影态作为入参喂给同一函数：
        /// 原先客户端对此完全无感（能拖起、等服务端拒绝），现在与服务端同解。
        /// </summary>
        private bool IsDraggableUnderOnlineMask(CardInstance inst)
        {
            if (inst == null) return false;
            return _maskMode switch
            {
                MaskMode.DeployCovert => DeployCovertEligibility.IsEligible(inst,
                    _matchClient?.ClientPlayerManager?.IsDeployCovertBlockedProjected(_viewSeat) == true),
                // 【2026-12-04·用户报障】建立资产过去"一律可拖"，于是拖一张【非资产】卡上去必被
                // 服务端 `TurnManager.EstablishAsset` 第 4.1 步拒，玩家只看到"操作被服务端拒绝"。
                // 现在与服务端同一份判据（`EstablishAssetEligibility`）：不可用的卡直接拖不起来、也不打绿罩。
                MaskMode.EstablishAsset => EstablishAssetEligibility.IsEligible(inst),
                _ => true,
            };
        }

        /// <summary>按当前蒙版刷新"本地手牌是否可拖起" + 手牌灰/绿蒙版视觉（对齐单机 RefreshHandMask）。
        /// 进入/退出蒙版时调用；手牌每帧不会重建，故需主动刷新。</summary>
        private void ApplyOnlineMaskDragGate()
        {
            if (_localHand == null || !GodotObject.IsInstanceValid(_localHand)) return;
            foreach (var child in _localHand.GetChildren())
            {
                if (child is not CardUI ui || !GodotObject.IsInstanceValid(ui)) continue;
                if (ui.Instance == null) { ui.CanDrag = false; ui.SetMask(null); continue; }
                ui.CanDrag = HandControls.Drag && !ui.Instance.IsHidden && IsDraggableUnderOnlineMask(ui.Instance);
                ApplyOnlineMaskToOneCard(ui);
            }
        }

        /// <summary>按当前蒙版为单张手牌设置灰/绿蒙版（对齐单机 Arena.Mask.ApplyMaskToOneCard）。</summary>
        private void ApplyOnlineMaskToOneCard(CardUI card)
        {
            if (card == null) return;
            // 【2026-11-07·用户口径】秘密派遣的可派遣卡由"深灰"改为**紫色高亮**（与落点紫框同色系）；
            // 不可派遣的卡保持原行为＝不打蒙版（用户确认："保持现状：不打蒙版"）。
            var purple = new Color(0.55f, 0.25f, 0.95f, 0.55f);  // 紫色蒙版（秘密派遣·可暗藏的角色卡）
            var green = new Color(0.2f, 0.8f, 0.3f, 0.55f);      // 绿色蒙版（建立资产·所有手牌）

            switch (_maskMode)
            {
                case MaskMode.DeployCovert:
                    // 仅"可派遣暗藏"的卡打紫色蒙版（角色卡且无【公开】且未被全局封锁）；
                    // 事务/附属/公开卡不打蒙版（不可暗藏）。
                    bool canCovert = DeployCovertEligibility.IsEligible(card.Instance,
                        _matchClient?.ClientPlayerManager?.IsDeployCovertBlockedProjected(_viewSeat) == true);
                    card.SetMask(canCovert ? purple : (Color?)null);
                    break;
                case MaskMode.EstablishAsset:
                    // 【2026-12-04】只有"建立资产资格成立"的卡打绿罩：【非资产】不打（拖也拖不起来，
                    // 见 `IsDraggableUnderOnlineMask`），避免"看着能用、拖上去被服务端拒"。
                    card.SetMask(EstablishAssetEligibility.IsEligible(card.Instance) ? green : (Color?)null);
                    break;
                default:
                    card.SetMask(null);
                    break;
            }
        }

        /// <summary>命中"场上卡"目标（**争夺区角色 / 附属区附属 / 资产区资产**，不含手牌/牌库/墓地，跳过隐藏占位；
        /// 对齐单机 `CardDragController.PickAreaCardAt` 的命中范围）。
        /// 【2026-10 用户口径·JC107】资产卡此前不在命中范围内 ⇒ "消灭目标附属**或资产**"在联机端
        /// 同样是"高亮却点不动"（拖到资产上也不认落点）；纳入后与单机同一份命中范围。</summary>
        private CardUI PickFieldCardAt(Vector2 globalPos, Func<CardInstance, bool> canPick = null)
        {
            CardUI best = null;
            int bestZ = int.MinValue;
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (ui.Instance.IsHidden) continue;
                if (canPick != null && !canPick(ui.Instance)) continue;
                var zone = ui.Instance.CurrentZone;
                if (zone != CardZone.AreaZone && zone != CardZone.AttachedZone && zone != CardZone.AssetZone) continue;
                if (!HitVisibleBoardControl(ui, globalPos)) continue;
                if (ui.ZIndex >= bestZ) { bestZ = ui.ZIndex; best = ui; }
            }
            return best;
        }

        /// <summary>命中点击处的合法目标卡 UID（激活拖拽落点判定）。</summary>
        private string PickLegalTargetAt(Vector2 globalPos)
        {
            var hit = PickFieldCardAt(globalPos);
            if (hit?.Instance == null) return null;
            return _activateLegalUids.Contains(hit.Instance.UID) ? hit.Instance.UID : null;
        }

        /// <summary>客户端按快照投影的费用修正计算某张卡的减费额。
        /// 【P1·同一判定】匹配规则改调服务端同一份 `CostModFilter.Matches`（旧语义：卡名含/组织等；
        /// 扩展语义：组织:/子类别:/域:/有域图标），避免"客户端显示 -1、服务端按 -0 结算"的两套逻辑。
        /// 纯展示，不参与结算。</summary>
        private int ComputeClientCostMod(CardInstance inst) => ComputeClientCostMod(_matchClient, inst);

        /// <summary>同上，但按**指定会话**取费用修正（自动让过逐座位判定时不能读当前视角那份）。</summary>
        private static int ComputeClientCostMod(IMatchClientView client, CardInstance inst)
        {
            var mods = client?.ClientCostMods;
            if (mods == null || mods.Count == 0 || inst?.PlayerTemplate == null || inst.IsHidden) return 0;
            var tmpl = inst.PlayerTemplate;
            int total = 0;
            foreach (var m in mods)
            {
                if (m == null || m.PlayerId != inst.ControllerId) continue;
                if (!string.IsNullOrEmpty(m.AffectedCardUid) && m.AffectedCardUid != inst.UID) continue;
                if (!string.IsNullOrEmpty(m.AttachmentHostFilter)) continue;
                if (Script.Manager.CostModFilter.Matches(m.FilterText, inst, tmpl.CardName, tmpl.Organization))
                    total += m.Amount;
            }
            return total;
        }

        /// <summary>重建世界牌库（地区牌堆）：用 WorldDeckZone 组件显示卡背堆叠 + 数量。</summary>
        private void RebuildWorldDeck()
        {
            if (_worldDeckZone == null) return;
            var wm = _matchClient?.ClientWorldDeckManager;
            if (wm == null) return;
            _worldDeckZone.Initialize(wm.Count, _areaCardUIScene);
        }

        /// <summary>重建场上地区：用 AreaSlot 槽位组件显示地区卡正面（与单机一致）。
        /// 地区数据在客户端投影 AreaManager（GetOrderedAreaInstances 按槽位排序），不在 ZoneManager 的 AreaZone 桶。
        /// <para>【7-1·第二批】<paramref name="areaInstances"/> 由调用方（`RebuildCardLayer`）取一次同时喂给签名与本方法，
        /// 保证"判脏"与"渲染"读的是同一份列表；传 `null` 等价于"当前没有任何地区"（仍会清空旧槽位）。</para></summary>
        private void RebuildAreas(System.Collections.Generic.List<CardInstance> areaInstances)
        {
            if (_matchClient?.ClientAreaManager == null) return;

            if (_areasContent == null) return;
            var wanted = new Dictionary<string, int>(StringComparer.Ordinal);
            if (areaInstances != null)
                for (int i = 0; i < areaInstances.Count; i++)
                    if (areaInstances[i]?.AreaTemplate != null)
                        wanted[areaInstances[i].UID] = i;

            // 先释放旧名称，避免互换槽位时 Godot 自动改名。留场子树不离开场景树。
            var kept = new Dictionary<string, AreaSlot>(StringComparer.Ordinal);
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                var card = slot.GetAreaCardUI();
                if (wanted.TryGetValue(slot.AreaUID, out int index)
                    && slot.Data?.UID == areaInstances[index].AreaTemplate.UID
                    && !slot.IsQueuedForDeletion() && slot.GetParent() == _areasContent
                    && GodotObject.IsInstanceValid(card) && !card.IsQueuedForDeletion()
                    && slot.IsAncestorOf(card))
                {
                    if (slot.AreaIndex != index + 1) slot.Name = $"MovingArea_{slot.AreaIndex}";
                    kept.Add(slot.AreaUID, slot);
                    continue;
                }
                UnmapAreaCard(card);
                UnmapCardsIn(slot.Player1Area);
                UnmapCardsIn(slot.Player2Area);
                ForgetRow(slot.Player1Area);
                ForgetRow(slot.Player2Area);
                slot.GetParent()?.RemoveChild(slot);
                slot.QueueFree();
            }

            _areaSlots.Clear();
            for (int i = 0; i < (areaInstances?.Count ?? 0); i++)
            {
                var inst = areaInstances[i];
                if (inst?.AreaTemplate == null) continue;
                bool reuse = kept.TryGetValue(inst.UID, out var slot);
                if (!reuse)
                {
                    slot = _areaSlotScene.Instantiate<AreaSlot>();
                    slot.SetupOnInsertion = true;
                    slot.MirrorSeats = ViewMirrored;
                    _areasContent.AddChild(slot);
                    slot.OnAreaDoubleClicked = OnOnlineAreaDoubleClicked;
                }
                slot.SetStatsDependencies(_matchClient.ClientZoneManager, _matchClient.ClientPlayerManager);
                slot.MirrorSeats = ViewMirrored;
                if (!reuse || slot.AreaIndex != i + 1) slot.Name = $"AreaSlot_{i + 1}";
                if (reuse)
                {
                    if (slot.AreaIndex != i + 1) slot.SetAreaIndex(i + 1);
                    slot.RefreshStatsLabels();
                    // 新布局和 ApplyArea 将按本次快照设置终点，不沿用上一次换位的目标。
                    slot.GetAreaCardUI().SmoothTarget = null;
                }
                else
                {
                    bool isTask = (inst.AreaTemplate.Category & CardCategory.Quest) != 0;
                    slot.Setup(inst, i + 1, isTask, _areaCardUIScene);
                }
                if (slot.GetIndex() != _areaSlots.Count) _areasContent.MoveChild(slot, _areaSlots.Count);
                var areaUi = slot.GetAreaCardUI();
                if (GodotObject.IsInstanceValid(areaUi)) _areaCardUIMap[inst.UID] = areaUi;
                _areaSlots.Add(slot);
            }
            ApplyMaskAreaHighlights(MaskAreaTint(MaskOf(_viewSeat)));
            ArrangeAreas();
            _pmPad?.SetAreaCount(_areaSlots.Count);   // PM 面板的"地区"下拉跟着重建（否则新增地区后选不到）
        }

        /// <summary>
        /// 【地区行动能力·2026-11】双击地区 → 上行 `ActivateAreaAbility`（DQ014 古城瓦莱塔 / DQ019 梦之回廊）。
        ///
        /// 客户端只做**能立刻判定失败的本地粗筛**（该地区确实声明了 `AreaActivated`；「横置本地区一个角色」类
        /// 代价时本人在该地区确有一个可横置的角色），其余门禁（行动权/堆叠/次数/费用/候选选定）一律交服务端
        /// ——服务端是唯一权威，客户端多算一遍只会制造"两边不一致"。
        /// 选哪一个角色被横置也由服务端问（`ChoiceRequest.Kind.SelectTarget`），客户端按既有 cat-1 通道点选。
        /// </summary>
        private void OnOnlineAreaDoubleClicked(string areaUid)
        {
            if (string.IsNullOrEmpty(areaUid) || _matchClient == null) return;
            var inst = _matchClient.ClientAreaManager?.GetOrderedAreaInstances()?
                .Find(a => a != null && string.Equals(a.UID, areaUid, StringComparison.Ordinal));
            var list = inst?.AreaTemplate?.EffectDataList;
            if (list == null) return;
            EffectData act = null;
            foreach (var e in list)
                if (e != null && e.Timing == EffectTiming.AreaActivated) { act = e; break; }
            if (act == null) return;   // 该地区没有行动能力：双击什么也不做

            // 【2026-11-02·参照玩家卡标准】可发动与否**优先采用服务端投影**（`GameViewSnap.AreaAbilities`，
            // 由 `LegalityProjection` 用 `GetAreaActivatableEffect` 算出，与权威入口同一串谓词）。
            // 与玩家卡同口径：客户端只显示/上行，不自己再算一遍门槛（本地粗筛只作无投影时的兜底）。
            // 只在本机视角座位 == 发动座位时采信投影（本地双开/观战下投影是"另一个座位"的结论）。
            var legalityView = ClientLegalityView;
            var proj = (legalityView != null && legalityView.ViewerPlayerId == _actingSeat)
                ? legalityView.AreaAbilities?.Find(a => a != null
                    && string.Equals(a.AreaUid, areaUid, StringComparison.Ordinal))
                : null;
            if (proj != null && !proj.Activatable)
            {
                GD.Print($"[ArenaOl] 双击地区 {areaUid}：服务端判定不可发动 —— {proj.BlockReason}");
                return;
            }

            if (proj == null && act.TapAreaCharacterCost)
            {
                var zm = _matchClient.ClientZoneManager;
                bool any = false;
                if (zm != null)
                    foreach (var c in zm.GetAreaCardsBySlot(areaUid))
                    {
                        if (c == null || c.IsDying || c.IsCovert || c.IsTapped) continue;
                        if (c.ControllerId != _actingSeat) continue;
                        if ((c.EffectiveCategoryFlag & CardCategory.Character) == 0) continue;
                        any = true;
                        break;
                    }
                if (!any)
                {
                    GD.Print($"[ArenaOl] 双击地区 {areaUid}：本人在该地区没有可横置的角色 → 不发意图");
                    return;
                }
            }

            _matchClient.SendIntentAs(_actingSeat, PlayerIntent.Kind.ActivateAreaAbility, areaUid, act.EffectId);
            GD.Print($"[ArenaOl] 上行 ActivateAreaAbility: 地区 {areaUid}（{inst.AreaTemplate?.CardName}），" +
                     $"效果 {act.EffectId}，身份 P{_actingSeat}");
        }

        private Vector2? _panOrigin;
        private double _panValue;
        private bool _panning;

        private bool PanAreas(InputEvent ev)
        {
            if (_areaScroll?.Visible != true || _activateDragSource != null || _activationTargetActive ||
                _activationSelectionBusy || _noticeWindowOpen || PhaseInputLocked)
            {
                _panOrigin = null;
                _panning = false;
                return false;
            }
            if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                _panOrigin = null;
                _panning = false;
                if (!mb.Pressed || mb.DoubleClick || !_areasContainer.GetGlobalRect().HasPoint(mb.GlobalPosition)
                    || _badgePeek?.ContainsGlobalPoint(mb.GlobalPosition) == true) return false;
                var hit = GetViewport().GuiGetHoveredControl();
                if (hit == null || (hit != _areasContainer && !_areasContainer.IsAncestorOf(hit))) return false;
                for (Node node = hit; node != null && node != _areasContainer; node = node.GetParent())
                    if (node is BaseButton or ScrollBar || node is CardUI { CanActivate: true } or CardUI { CanDrag: true })
                        return false;
                _panOrigin = mb.GlobalPosition;
                _panValue = _areaScroll.Value;
            }
            if (ev is InputEventMouseMotion motion && _panOrigin is Vector2 start)
            {
                if ((motion.ButtonMask & MouseButtonMask.Left) == 0) { _panOrigin = null; _panning = false; return false; }
                float dx = motion.GlobalPosition.X - start.X;
                if (!_panning && Mathf.Abs(dx) < 8) return false;
                _panning = true;
                _areaScroll.Value = _panValue - dx;
                return true;
            }
            return false;
        }

        private void BuildAreaViewport()
        {
            if (_areasContainer?.GetParent() is not Control center) return;
            _areasContainer.ClipContents = true;
            _areasContent = new Control { Name = "RegionContent", MouseFilter = MouseFilterEnum.Ignore };
            _areasContainer.AddChild(_areasContent);
            _areaScroll = new HScrollBar
            {
                Name = "RegionScrollbar",
                Visible = false,
                Step = 1,
                ZIndex = Layers.BattlefieldHud,
                ZAsRelative = false,
            };
            center.AddChild(_areaScroll);
            UITheme.ApplyScrollBar(_areaScroll);
            _areaScroll.ValueChanged += value => ApplyAreaScroll((float)value);
            center.Resized += ArrangeAreas;

            foreach (string panelPath in new[] { "StackPanel", "ActionPanel" })
                if (GetNodeOrNull<Control>(panelPath) is Control panel)
                {
                    panel.ZIndex = Layers.BattlefieldHud;
                    panel.ZAsRelative = false;
                    panel.ItemRectChanged += ArrangeAreas;
                }
            Resized += ArrangeAreas;
            ArrangeAreas();
        }

        internal static (float SlotWidth, float ContentWidth) MeasureAreaStrip(float width, int count)
        {
            const float gap = 12f;
            if (count <= 0) return (0f, width);
            float slotWidth = Mathf.Clamp((width - (count - 1) * gap) / count,
                Mathf.Min(width, 340f), 480f);
            return (slotWidth, Mathf.Max(width, slotWidth * count + (count - 1) * gap));
        }

        private (Control Content, int Generation, int Count, Vector2 Center, float Left, float Width) _areaLayout;

        private void ArrangeAreas()
        {
            if (_areasContainer?.GetParent() is not Control center || _areaScroll == null) return;
            if (_taskRegionShift != null) TickTaskRegionShift(1f);
            const float margin = 12f;
            const float gap = 12f;
            const float scrollHeight = 16f;
            var stack = GetNodeOrNull<Control>("StackPanel");
            var actions = GetNodeOrNull<Control>("ActionPanel");
            float left = stack == null ? 0f : stack.GetGlobalRect().End.X - center.GlobalPosition.X + margin;
            float right = actions == null ? center.Size.X : actions.GetGlobalRect().Position.X - center.GlobalPosition.X - margin;
            right = Mathf.Clamp(right, left + 1f, Mathf.Max(left + 1f, center.Size.X));
            float width = right - left;
            int count = _areaSlots.Count;
            // 滚动由 ValueChanged 单独处理。槽位换位、替换及窗口变化都会使布局失效。
            var layout = (_areasContent, Gen(RebuildPart.Areas), count, center.Size, left, width);
            if (_areaLayout == layout) return;
            _areaLayout = layout;
            var (slotWidth, contentWidth) = MeasureAreaStrip(width, count);
            bool overflow = contentWidth > width + 0.5f;
            float slotHeight = Mathf.Max(1f, center.Size.Y - (overflow ? scrollHeight : 0f));
            double scroll = overflow ? Math.Min(_areaScroll.Value, contentWidth - width) : 0;
            _areasContainer.OffsetLeft = left;
            _areasContainer.OffsetRight = right - center.Size.X;
            _areasContainer.OffsetBottom = overflow ? -scrollHeight : 0;
            _areasContent.Size = new Vector2(contentWidth, slotHeight);
            _areaScroll.Position = new Vector2(left, slotHeight);
            _areaScroll.Size = new Vector2(width, scrollHeight);
            _areaScroll.MaxValue = contentWidth;
            _areaScroll.Page = width;
            _areaScroll.SetValueNoSignal(scroll);
            _areaScroll.Visible = overflow;
            ApplyAreaScroll((float)scroll);

            float total = count > 0 ? count * slotWidth + (count - 1) * gap : 0;
            float startX = Mathf.Max(0f, (width - total) / 2f);
            for (int i = 0; i < count; i++)
            {
                var slot = _areaSlots[i];
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                // 【2026-10·对齐单机 Arena.Layout.ArrangeAreas】单机在写完 Size 后还做两件事：
                //  ① anchors 归零 —— 防止场景里残留的 anchor 让 Size/Position 被布局系统二次修正；
                //  ② UpdateLayout() —— 按槽位当前 Size 重算 Player1Area/CardContainer/Player2Area 的
                //     Size 与 Position。槽位尺寸一变（P2: 400×580 → 480×540），不重算子容器就会与视觉错位。
                slot.Position = new Vector2(startX + i * (slotWidth + gap), 0);
                slot.Size = new Vector2(slotWidth, slotHeight);
                slot.AnchorLeft = 0; slot.AnchorRight = 0;
                slot.AnchorTop = 0; slot.AnchorBottom = 0;
                slot.ZIndex = Layers.AreaSlotBase;
                slot.ZAsRelative = false;
                slot.UpdateLayout();
            }
        }

#if GODOT_WEB
        private bool _areaCullDirty, _areaWasFlying;
        private void UpdateAreaCulling(bool flying)
        {
            if (_areaScroll == null || (!_areaScroll.Visible && !_areaCullDirty)) return;
            flying = flying && _areaScroll.Visible;
            if (!_areaCullDirty && flying == _areaWasFlying) return;
            _areaWasFlying = flying;
            _areaCullDirty = false;
            // Keep layout, input and animation processing live. Allow an extra card
            // beyond the clip for rotated cards and peeks. Restore all slots in flight.
            float left = -_areasContent.Position.X - 240;
            float right = left + _areasContainer.Size.X + 480;
            foreach (var slot in _areaSlots)
            {
                if (!GodotObject.IsInstanceValid(slot)) continue;
                float x = slot.Position.X;
                slot.SetViewportCulled(_areaScroll.Visible && !flying &&
                    (x + slot.Size.X < left || x > right));
            }
        }
#endif
        private void ApplyAreaScroll(float value)
        {
#if GODOT_WEB
            _areaCullDirty = true;
#endif
            Vector2 previous = _areasContent.GlobalPosition;
            _areasContent.Position = new Vector2(-value, 0f);
            Vector2 shift = _areasContent.GlobalPosition - previous;
            if (shift.IsZeroApprox()) return;

            foreach (var card in _cardUIMap.Values)
                if (GodotObject.IsInstanceValid(card) && _areasContent.IsAncestorOf(card))
                    card.TargetPosition += shift;
            foreach (var card in _areaCardUIMap.Values)
                if (GodotObject.IsInstanceValid(card) && _areasContent.IsAncestorOf(card) && card.SmoothTarget.HasValue)
                    card.SmoothTarget += shift;
            CollapseHoverPeeks();
        }

        private bool AreaViewportContains(Vector2 point) =>
            _areasContainer == null || _areasContainer.GetGlobalRect().HasPoint(point);

        private bool HitVisibleBoardControl(Control control, Vector2 point) =>
            (_areasContent == null || !_areasContent.IsAncestorOf(control) || AreaViewportContains(point))
            && CardLayoutHelper.VisualGlobalRect(control).HasPoint(point);

        private Rect2 ClipAreaChildRect(Control control, Rect2 rect) =>
            _areasContent?.IsAncestorOf(control) == true ? rect.Intersection(_areasContainer.GetGlobalRect()) : rect;

        private void RebuildInto(Control container, System.Collections.Generic.IEnumerable<CardInstance> instances,
            int seat, string signature)
        {
            var pool = new PlayerCards(container, _cardUIMap, this, pool: _handPools[seat - 1], fades: _uiFades);
            var previous = _shownHands[seat - 1];
            var updated = _nextHandStamps[seat - 1];
            updated.Clear();
            bool isLocalHand = container == HandCtr(_viewSeat);
            if (isLocalHand) { _localHand = container; _localHandOwner = _viewSeat; }
            foreach (var inst in instances ?? System.Array.Empty<CardInstance>())
            {
                if (inst == null || _rebuiltUids.Contains(inst.UID)) continue;
                // 【Phase B 信息隔离】隐藏区占位（对手手牌）：只画卡背、不参与交互与减费显示。
                if (inst.IsHidden)
                {
                    var hiddenUi = pool.Take(inst, hidden: true);
                    if (!previous.ContainsKey(hiddenUi)) hiddenUi.Setup(null);
                    else if (hiddenUi.IsFaceUp) hiddenUi.SetFace(false);
                    updated[hiddenUi] = null;
                    hiddenUi.CanDrag = false;
                    _cardUIMap[inst.UID] = hiddenUi;
                    _rebuiltUids.Add(inst.UID);
                    continue;
                }
                // CardUI 只支持玩家卡（PlayerCardData）；地区卡/秘社卡 PlayerTemplate 为 null，跳过避免误报/背面
                if (inst.PlayerTemplate == null) continue;
                _rebuiltUids.Add(inst.UID);
                var ui = pool.Take(inst);
                ui.SetTapped(false);
                // 同一节点、同一实例、卡面签名相同时保留纹理与数值。拖拽、蒙版和事件仍按本次状态刷新。
                var range = _handRanges[inst];
                bool reused = previous.TryGetValue(ui, out var stamp);
                if (!reused || stamp == null || !signature.AsSpan(range.Start, range.Length).SequenceEqual(stamp.AsSpan()))
                {
                    stamp = signature.Substring(range.Start, range.Length);
                    SetupCardUI(ui, inst, range.Cost);
                }
                updated[ui] = stamp;
                // 输入隔离：仅本地玩家的手牌可拖拽出牌/派遣/资产；对手手牌只读展示
                // 蒙版资格预检（对齐单机 CardDragController.IsDraggableUnderMask → TurnManager.CanDeployCovert）：
                // 派遣暗藏蒙版下，不具备资格的卡（非角色卡 / 带【公开】）不允许被拖起。
                ui.HandPress = isLocalHand ? PressHand : null;
                ui.CanDrag = isLocalHand && range.Drag && HandControls.Drag;
                // 【2026-11-07·用户口径】蒙版视觉必须随重建一起补：切视角（F1/F2）后手牌容器整套重建，
                // 而蒙版是按座位保留的（见 `_maskBySeat`）⇒ 切到"开着建立资产/秘密派遣"的座位时，
                // 新造的手牌要立刻带上绿/紫蒙版，否则要等玩家再点一次按钮才出现。
                if (isLocalHand && (!reused || _maskMode != MaskMode.None || _shownHandMasks[seat - 1] != _maskMode))
                    ApplyOnlineMaskToOneCard(ui);
                if (isLocalHand && !reused)
                {
                    ui.CardDragStarted -= BeginHandTargetArrow;
                    ui.CardDragEnded -= OnLocalHandCardDragEnded;
                    ui.CardDragStarted += BeginHandTargetArrow;
                    ui.CardDragEnded += OnLocalHandCardDragEnded;
                }
                if (reused) _cardUIMap[inst.UID] = ui;
                else RegisterOnlineCardUI(inst, ui);
            }
            _shownHands[seat - 1] = updated;
            previous.Clear();
            _nextHandStamps[seat - 1] = previous;
            _shownHandMasks[seat - 1] = _maskMode;
            pool.Finish();
        }

        // ==================== 【2026-11-08·7-1】分区脏重建 ====================
        //
        // 目的：`--wp-timing2` 实测一次重建 111ms，其中玩家区 76ms（68%）——而绝大多数快照
        // **只动其中一两个区**（结算收尾只动堆叠；抽牌只动手牌；对手出牌只动争夺区）。
        // 改造前的做法是每份快照整桌 `ClearAllUI` + 逐区重建，等于"没变也跟着重跑"。
        //
        // 🔴 红线（顺位表 §三 + 用户 2026-11-08 批准口径）：
        //   ① 签名决定是否重放。玩家区按权威列表顺序复用同容器节点，跨区仍重新创建。
        //   ② `ArrangeAll` / `SyncSmoothTargets` **不分区**，恒在所有分区重放之后执行（幂等）。
        //   ③ 分区清理**只能清本容器的节点**，且必须同步摘掉它们在 UI 映射里的登记
        //      （整桌清空时代 `ClearAllUI` 兜底，分区化后没有兜底了）。

        /// <summary>
        /// 分区粒度＝**容器**。枚举顺序＝重放顺序，**不得调整**：手牌排在争夺区之前，
        /// 跨区移动时"先摘后建"依赖这个顺序（后建的那一方写入的映射才是最新一次）。
        ///
        /// 第一批（玩家区，76ms/68%）：手牌×2 / 墓地 / 资产×2 —— 容器明确、无槽位耦合。
        /// 第二批（地区 25ms + 争夺区 27ms + 其余 25ms ≈ 77ms）：地区 / 争夺区 / 秘社 / 附属封印 /
        /// 分数区 / 世界牌堆。它们不再是"互不相干"的容器，而是有**结构性依赖**：
        ///
        /// | 上游重放 | 必须连带重放 | 为什么 |
        /// |---|---|---|
        /// | `Areas` | `AreaZone` / `AttachSeal` | 地区替换或换位后，更新角色及附属的归属与位置 |
        /// | `AreaZone` | `AttachSeal` | 复用角色前先移除附属节点，随后按最新角色顺序合并排版 |
        /// | `Council` | `AttachSeal` | 秘社卡节点整批换新 ⇒ 结附秘社卡的附属在重放时读的 `hostUi` 是**旧**节点（已释放） |
        ///
        /// 🔴 依赖用 `_partGen`（代数）表达，**不用 if 链**：上游重放即 `Gen(上游)++`，
        /// 下游签名串上 `Gen(上游)` ⇒ 上游一动下游签名必变。原因：签名相同**不代表**下游节点还活着
        /// （节点是被上游销毁的），靠"再算一遍自己的签名"永远判不出来。
        /// </summary>
        private enum RebuildPart
        {
            Hand1, Hand2, Graveyard, Asset1, Asset2,
            Areas, AreaZone, Council, AttachSeal, Score, WorldDeck,
        }

        /// <summary>
        /// 每个分区被**重放**过的次数（第二批引入）。下游签名串上上游代数 ⇒ 上游重放必带动下游。
        /// 只用于"要不要重放"的判定，不参与任何"做什么"的推理（与签名同一红线）。
        /// </summary>
        private readonly Dictionary<RebuildPart, int> _partGen = new();

        private int Gen(RebuildPart part) => _partGen.TryGetValue(part, out var g) ? g : 0;

        /// <summary>每个分区上一次重放时的签名（缺失 ⇒ 必须重放）。</summary>
        private readonly Dictionary<RebuildPart, string> _partSig = new();

        /// <summary>
        /// 为 `false` 时**下一次**重建走整桌清空（`ClearAllUI`）并重建分区历史。
        ///
        /// 必须置 `false` 的时机：**容器归属本身会变**的场景 —— 切视角（`HandCtr/GraveZoneOf`
        /// 都按 `_viewSeat` 归一，换视角后同一张卡画到另一个容器上）／换局／装配战场。
        /// 不置的话按新视角的容器去清，旧容器里的节点会残留成"两张一样的卡"。
        /// </summary>
        private bool _partHistoryReady;

        /// <summary>
        /// 【7-1】强制整桌重建（诊断 / 守门测试用）。为 `true` 时每次重建都等价于改造前行为，
        /// 守门测试靠它在同一份操作序列上比对"分区重建 vs 全量重建"的 UI 状态指纹是否一致
        /// —— 这是签名**完备性**唯一可判定的验证手段（跑得再多也不能证明，但覆盖到的差异必然被抓）。
        /// </summary>
        public bool ForceFullRebuild { get; set; }

        /// <summary>
        /// 【7-1】测试钩子：置 `true` 后**下一份**快照即便内容零变化也进卡片层重建。
        ///
        /// 为什么需要：A1 已有"零变化 ⇒ 只刷外观、卡片节点不动"的快捷路径（它比 7-1 更早、
        /// 也更激进——连一次遍历都不做）。`PartialRebuildTests` 要在**同一份权威状态**上
        /// 比对"分区重建 vs 全量重建"的指纹，若被那条快捷路径拦在门外就什么也比不出来。
        /// </summary>
        public bool ForceNextRebuildForTest { get; set; }

        /// <summary>最近一次重建实际重放了哪些分区（供打点与测试断言"该跳的真的跳了"）。</summary>
        public string LastRebuiltPartsForTest { get; private set; } = "";

        /// <summary>本份快照跳过的分区数（打点用）。</summary>
        public int LastSkippedPartsForTest { get; private set; }

        /// <summary>
        /// 卡片层重建次数（每次 `RebuildCardLayer` 走完 +1）。
        /// 【7-1】测试靠它判断"我推的那份快照到底被应用了没有"——`PushSnapshot` 只是入队，
        /// 应用还要过队列与冷却；固定 `Pump(800)` 在慢机器上会偶发读到上一份的结论。
        /// </summary>
        public int RebuildCountForTest { get; private set; }

        /// <summary>切视角 / 换局后调用：下一次重建退回整桌清空（见 `_partHistoryReady` 的注释）。</summary>
        private void InvalidatePartHistory()
        {
            _partHistoryReady = false;
#if GODOT_WEB
            _openingSnapshot = null;
#endif
        }

        /// <summary>把容器里**即将被销毁**的卡节点从各 UI 映射中摘掉。</summary>
        /// <remarks>
        /// 🔴 只摘**本容器内**的节点，不按 uid 盲摘。原因：跨区移动（争夺区 → 手牌）时，
        /// 手牌区先重建并写入 `_cardUIMap[uid] = 新节点`，随后争夺区重建若按"上次的 uid 列表"盲摘，
        /// 摘掉的正是手牌刚建的新节点 ⇒ 该卡变成"看得见但不响应、`SyncSmoothTargets` 也跳过"的幽灵。
        /// 按节点引用摘则天然免疫：命中的一定是本容器里那个即将被释放的旧节点。
        /// </remarks>
        private void UnmapCardsIn(Node container)
        {
            // 【2026-11-12】不只是 null：容器可能已被（误）释放成悬空引用，`GetChildren()` 会抛
            // `ObjectDisposedException` 并**中断整帧重建**（表现为"全桌卡挤左上角"）。
            // 映射摘不摘在两可之间，但绝不能让它把重建带崩 —— 后续 `IsInstanceValid` 守卫会兜住。
            if (container == null || !GodotObject.IsInstanceValid(container)) return;
            List<CardUI> doomed = null;
            foreach (Node child in container.GetChildren())
                if (child is CardUI c && GodotObject.IsInstanceValid(c)) (doomed ??= new List<CardUI>()).Add(c);
            if (doomed == null) return;
            UnmapValues(_cardUIMap, doomed);
            UnmapValues(_graveyardCardUIMap, doomed);
            UnmapValues(_councilCardUIMap, doomed);
        }

        private static void UnmapValues<T>(Dictionary<string, T> map, List<CardUI> doomed) where T : Node
        {
            if (map == null || map.Count == 0) return;
            List<string> drop = null;
            foreach (var kv in map)
            {
                if (kv.Value == null) { (drop ??= new List<string>()).Add(kv.Key); continue; }
                foreach (var ui in doomed)
                    if (ReferenceEquals(kv.Value, ui)) { (drop ??= new List<string>()).Add(kv.Key); break; }
            }
            if (drop == null) return;
            foreach (var k in drop) map.Remove(k);
        }

        // ---------- 分区签名 ----------
        // 口径：**取"渲染结果"，不取"渲染输入"**。只要签名一致，重建跑出来的节点必然逐项一致，
        // 所以"跳"这件事是安全的（这条不变量由 `PartialRebuildTests` 的指纹比对守门）。
        // 反过来，签名里少放一项 ⇒ 该项变了却不重建 ⇒ 显示不刷新，这是本批唯一的新增风险源。

        /// <summary>手牌分区签名：身份 / 朝向 / 隐藏占位 / 减费提示 / 可拖拽判定 / 蒙版视觉。</summary>
        // 分区签名判断是否重新排布，签名内的卡片段判断是否需要重绘牌面。
        private readonly record struct FieldStamp(string Face, string Stats, string Badges);
        private readonly Dictionary<CardInstance, (int Start, int StatsStart, int BadgeStart, int End)> _fieldRanges = new();
        private Dictionary<CardUI, FieldStamp> _shownField = new();
        private Dictionary<CardUI, FieldStamp> _shownAttachments = new();

        private bool BindFieldCard(CardUI ui, CardInstance inst, string signature,
            Dictionary<CardUI, FieldStamp> previous, Dictionary<CardUI, FieldStamp> updated)
        {
            var (start, statsStart, badgeStart, end) = _fieldRanges[inst];
            bool reused = previous.TryGetValue(ui, out var stamp);
            var face = signature.AsSpan(start, statsStart - start);
            var stats = signature.AsSpan(statsStart, badgeStart - statsStart);
            var badges = signature.AsSpan(badgeStart, end - badgeStart);
            bool faceChanged = !reused || !face.SequenceEqual(stamp.Face.AsSpan());
            if (faceChanged)
            {
                SetupCardUI(ui, inst, ComputeClientCostMod(inst));
                stamp = new FieldStamp(face.ToString(), stats.ToString(), badges.ToString());
            }
            else
            {
                // 数值与魔法领域变化不影响卡图、尺寸及横置方向。
                if (!stats.SequenceEqual(stamp.Stats.AsSpan()))
                {
                    ui.RefreshStats();
                    stamp = stamp with { Stats = stats.ToString() };
                }
                if (!badges.SequenceEqual(stamp.Badges.AsSpan()))
                {
                    ApplyCardBadgesIfOnField(ui, inst);
                    stamp = stamp with { Badges = badges.ToString() };
                }
            }
            updated.Add(ui, stamp);
            ui.SetTapped(inst.IsTapped);
            ui.CanDrag = false;
            if (reused) _cardUIMap[inst.UID] = ui;
            else RegisterOnlineCardUI(inst, ui);
            return faceChanged;
        }

        private readonly Dictionary<CardInstance, (int Start, int Length, int Cost, bool Drag)> _handRanges = new();
        private readonly System.Text.StringBuilder _handSignature = new(512);
        private readonly List<string> _signatureCategories = new(8);
        private readonly MaskMode[] _shownHandMasks = new MaskMode[2];
        private readonly Dictionary<CardUI, string>[] _nextHandStamps = { new(), new() };
        private readonly Dictionary<CardUI, string>[] _shownHands = { new(), new() };

        private string SigHand(int seat, System.Collections.Generic.List<CardInstance> list)
        {
            _handRanges.Clear();
            var sb = _handSignature.Clear();
            sb.Append('v').Append(_viewSeat).Append('/').Append((int)MaskOf(_viewSeat)).Append('|');
            if (list != null)
            {
                bool local = seat == _viewSeat;   // `CanDrag` 只有本地手牌才看可拖拽判定（见 RebuildInto）
                foreach (var inst in list)
                {
                    if (inst == null) continue;
                    int start = sb.Length;
                    sb.Append(inst.StableId).Append(':').Append(inst.UID).Append(':')
                      .Append(inst.PlayerTemplate?.UID ?? "-").Append(':');
                    if (inst.IsHidden) { sb.Append("H;"); continue; }   // 占位分支只画卡背
                    int cost = ComputeClientCostMod(inst);
                    sb.Append(CardFaceRule.IsFaceUp(inst, _viewSeat) ? '1' : '0').Append(':')
                      .Append(Script.IO.WebSafeText.Int(cost)).Append(':');   // 费用修正可为负
                    AppendPlateSig(sb, inst);
                    AppendSubCategorySig(sb, inst);   // 【批5 第 2 条】手牌也会被 XQ015 改写类别
                    sb.Append(':').Append((int)inst.EffectiveCategoryFlag).Append(':').Append(inst.IsTransformed);
                    bool drag = local && IsDraggableUnderOnlineMask(inst);
                    _handRanges[inst] = (start, sb.Length - start, cost, drag);
                    sb.Append(drag ? '1' : '0').Append(';');
                }
            }
            // Avoid materializing another full hand string on a stack-only update.
            var part = seat == 1 ? RebuildPart.Hand1 : RebuildPart.Hand2;
            return FinishSignature(sb, _partSig.GetValueOrDefault(part));
        }

        private static string FinishSignature(System.Text.StringBuilder sb, string previous)
        {
            if (previous != null && previous.Length == sb.Length)
            {
                int offset = 0;
                foreach (var chunk in sb.GetChunks())
                {
                    if (!chunk.Span.SequenceEqual(previous.AsSpan(offset, chunk.Length))) return sb.ToString();
                    offset += chunk.Length;
                }
                return previous;
            }
            return sb.ToString();
        }

        private readonly string[] _graveSignatures = new string[2];

        private readonly System.Text.StringBuilder _pileSignature = new(256);
        private string SigGraveyard(List<CardInstance> list, string previous)
        {
            var sb = _pileSignature.Clear();
            sb.Append('v').Append(_viewSeat).Append('|');
            AppendGraveSig(sb, list);
            return FinishSignature(sb, previous);
        }

        private void AppendGraveSig(System.Text.StringBuilder sb, System.Collections.Generic.List<CardInstance> list)
        {
            if (list == null) return;
            foreach (var inst in list)
            {
                // 与 `RebuildGraveyardInto` 的过滤条件同源：只要玩家卡、不要占位。
                if (inst == null || inst.PlayerTemplate == null || inst.IsHidden) continue;
                int cost = ComputeClientCostMod(inst);
                int start = sb.Length;
                sb.Append(inst.StableId).Append(':').Append(inst.UID).Append(':')
                  .Append(inst.PlayerTemplate.UID).Append(':')
                  .Append(CardFaceRule.IsFaceUp(inst, _viewSeat) ? '1' : '0').Append(':');
                sb.Append(Script.IO.WebSafeText.Int(cost)).Append(':');
                AppendPlateSig(sb, inst);
                AppendSubCategorySig(sb, inst);   // 【批5 第 2 条】墓地卡面同样显示子类型
                sb.Append(';');
                _pileRanges[inst] = (start, sb.Length - start, cost);
            }
        }

        /// <summary>资产分区签名：身份 / 朝向 / 减费提示 / 横置（`RebuildAssetsInto` 全部会设）。</summary>
        private string SigAsset(int seat, System.Collections.Generic.List<CardInstance> list)
        {
            var sb = _pileSignature.Clear();
            sb.Append('v').Append(_viewSeat).Append('|');
            if (list != null)
            {
                foreach (var inst in list)
                {
                    if (inst?.PlayerTemplate == null) continue;
                    int cost = ComputeClientCostMod(inst);
                    int start = sb.Length;
                    sb.Append(inst.StableId).Append(':').Append(inst.UID).Append(':')
                      .Append(inst.PlayerTemplate.UID).Append(':')
                      .Append(CardFaceRule.IsFaceUp(inst, _viewSeat) ? '1' : '0').Append(':')
                      .Append(Script.IO.WebSafeText.Int(cost)).Append(':')   // 费用修正可为负
                      .Append(inst.IsTapped ? '1' : '0').Append(':');
                    AppendPlateSig(sb, inst);
                    AppendSubCategorySig(sb, inst);   // 【批5 第 2 条】资产区角色/附属卡面也显示子类型
                    sb.Append(';');
                    _pileRanges[inst] = (start, sb.Length - start, cost);
                }
            }
            return FinishSignature(sb, _partSig.GetValueOrDefault(seat == 1 ? RebuildPart.Asset1 : RebuildPart.Asset2));
        }

        // ---------- 第二批分区签名（地区 / 争夺区 / 秘社 / 附属封印 / 分数区 / 世界牌堆） ----------
        //
        // 与第一批同一口径：**取"渲染结果"，不取"渲染输入"**。
        // 第二批多一层难点：**结构性依赖**（见 `RebuildPart` 的依赖表）。上游重放会销毁下游的节点，
        // 这时下游"自己的签名"一点没变、但节点已经不在了 ⇒ 只能把上游的**重放代数** `Gen(上游)` 串进下游签名。

        /// <summary>
        /// 单张卡的**通用**指纹：身份 / 模板 / 朝向 / 横置 / 减费 / 角标。
        ///
        /// 角标（`封印区×N` / `附属区×N` / 指示物）必须进来：`SetupCardUI → ApplyCardBadgesIfOnField`
        /// 只在**建节点时**写一次，而宿主卡自己所在的区/朝向/横置可能完全没变（变的是它的附属数）
        /// ⇒ 漏了它就会出现"附属被消灭了、宿主还挂着 ×2"，而且只在特定序列下复现。
        /// </summary>
        private void AppendCardSig(System.Text.StringBuilder sb, CardInstance inst, bool field = false)
        {
            if (inst == null) { sb.Append("-;"); return; }
            // 横置影响布局，独立于牌面和角标。附属排序、宿主和地区同样只影响外层签名。
            sb.Append(inst.IsTapped ? '1' : '0').Append(':');
            int start = sb.Length;
            if (field)
                sb.Append((int)inst.EffectiveCategoryFlag).Append(':').Append(inst.IsTransformed).Append(':')
                  .Append(inst.IsCovert).Append(':').Append(inst.IsPlanFaceDown).Append(':')
                  .Append(inst.IsSeal).Append(':').Append(inst.IsAttached).Append(':');
            sb.Append(inst.StableId).Append(':').Append(inst.UID).Append(':')
              .Append(inst.PlayerTemplate?.UID ?? "-").Append(':')
              .Append(inst.IsHidden ? 'H' : (CardFaceRule.IsFaceUp(inst, _viewSeat) ? '1' : '0')).Append(':')
              .Append(Script.IO.WebSafeText.Int(ComputeClientCostMod(inst))).Append(':');   // 费用修正可为负
            AppendSubCategorySig(sb, inst);   // 【批5 第 2 条】子类别改写（XQ015）必须能触发重建
            int statsStart = sb.Length;
            AppendPlateSig(sb, inst, includeCounters: false);
            int badgeStart = sb.Length;
            AppendBadgeSig(sb, inst);
            if (field) _fieldRanges[inst] = (start, statsStart, badgeStart, sb.Length);
            sb.Append(';');
        }

        // 即使地区总数不变，两张卡也可能分别获得和失去能力。按实际展示值判定分区刷新。
        private void AppendPlateSig(System.Text.StringBuilder sb, CardInstance inst, bool includeCounters = true)
        {
            if (inst?.PlayerTemplate == null || inst.IsHidden) return;
            var pm = _matchClient?.ClientPlayerManager;
            sb.Append(Script.IO.WebSafeText.Int(AreaStatsCalculator.ValueOf(inst, CombatManager.CombatType.Investigation, pm))).Append('/')
              .Append(Script.IO.WebSafeText.Int(AreaStatsCalculator.ValueOf(inst, CombatManager.CombatType.Strength, pm))).Append('/')
              .Append(Script.IO.WebSafeText.Int(AreaStatsCalculator.ValueOf(inst, CombatManager.CombatType.Power, pm))).Append('/')
              .Append(Script.IO.WebSafeText.Int(inst.CurrentDefense)).Append('|');
            foreach (var domain in inst.MagicDomains)
                sb.Append(Script.IO.WebSafeText.Int((int)domain)).Append('/');
            sb.Append('|');
            if (includeCounters && inst.Counters?.Count > 0)
                foreach (var text in CardBadges.BuildCounterTexts(inst)) sb.Append(text).Append('/');
        }

        /// <summary>
        /// 【批5·2026-11-12 用户实测·第 2 条】**子类别必须进签名**。
        ///
        /// 现象：XQ015「爱弗罗德庄园」结算（"所有你所拥有的人类角色牌类别改为吸血鬼"）之后，
        /// 卡面「子类型：人类/…」**不刷新**，要等玩家下一次出牌（顺带改了横置/费用等已进签名的字段）
        /// 才变成「吸血鬼」—— 典型"签名漏项 ⇒ 该项变了却不重建"。
        ///
        /// 为什么不复用 `EffectiveSubCategories` 的直接枚举：底层是 `HashSet`，枚举顺序随
        /// 增删历史漂移 ⇒ 内容没变也能算出不同签名 ⇒ 每份快照白重建一次。这里**排序后**再写，
        /// 保证"内容相同 ⇒ 签名相同"。
        ///
        /// 覆盖范围：所有会 `SetupCardUI`（从而写 `_subCategoriesLabel`）的分区 —— 争夺区 / 结附封印 /
        /// 分数区走 <see cref="AppendCardSig"/>；手牌 / 资产 / 墓地各有自己的签名，逐个补一行。
        /// </summary>
        private void AppendSubCategorySig(System.Text.StringBuilder sb, CardInstance inst)
        {
            if (inst == null) { sb.Append("-|"); return; }
            // The effective list includes external grants and suppressions. Recompute
            // it each time but sort a single arena-owned buffer instead of two copies.
            _signatureCategories.Clear();
            inst.CopyEffectiveSubCategoriesTo(_signatureCategories);
            if (_signatureCategories.Count > 1) _signatureCategories.Sort(StringComparer.Ordinal);
            foreach (var category in _signatureCategories) sb.Append(category).Append('+');
            sb.Append('|');
        }

        /// <summary>角标输入（与 `CardBadges.ApplyFor` 同源：附属数 / 封印数 / 指示物文本）。</summary>
        private static void AppendBadgeSig(System.Text.StringBuilder sb, CardInstance inst)
        {
            int attached = 0, sealedCount = 0;
            if (inst.AttachedCards != null)
                foreach (var m in inst.AttachedCards)
                    if (m != null && ReferenceEquals(m.AttachedTo, inst)) attached++;
            if (inst.SealedCards != null)
                foreach (var s in inst.SealedCards)
                    if (s != null && ReferenceEquals(s.SealedBy, inst)) sealedCount++;
            sb.Append(attached).Append('/').Append(sealedCount);
            if (inst.Counters == null || inst.Counters.Count == 0) return;
            var counters = CardBadges.BuildCounterTexts(inst);
            if (counters != null)
                foreach (var t in counters) sb.Append('/').Append(t);
        }

        /// <summary>
        /// 地区不属于玩家卡桶。按快照槽号核对顺序，避免只换位时被零变化快捷路径跳过。
        /// </summary>
        private bool AreaSetChanged(GameSnapshot next)
        {
            int count = 0;
            if (next?.AreaCards != null)
                foreach (var area in next.AreaCards)
                {
                    if (area == null || string.IsNullOrEmpty(area.Uid)) continue;
                    count++;
                    if (!Script.IO.WebSafeText.TryParseInt(area.ZoneDetailId, out int index) || index < 1 || index > _areaSlots.Count)
                        return true;
                    var slot = _areaSlots[index - 1];
                    if (!GodotObject.IsInstanceValid(slot) || slot.AreaUID != area.Uid
                        || slot.Data?.UID != area.TemplateUid) return true;
                }
            return count != _areaSlots.Count;
        }

        /// <summary>
        /// 地区结构只看顺序、实例、模板和镜像。
        /// </summary>
        private string SigAreas(System.Collections.Generic.List<CardInstance> areaInstances)
        {
            var sb = new System.Text.StringBuilder(96);
            sb.Append('m').Append(ViewMirrored ? '1' : '0').Append(':');
            if (areaInstances != null)
            {
                for (int i = 0; i < areaInstances.Count; i++)
                {
                    var inst = areaInstances[i];
                    if (inst?.AreaTemplate == null) continue;
                    // 索引也要进：`ApplyAreaBackdrop` 按序号取场景图，序号一变同一个地区也得换背景。
                    sb.Append(i).Append(':').Append(inst.UID).Append(':').Append(inst.AreaTemplate.UID).Append(':');
                    sb.Append(';');
                }
            }
            return sb.ToString();
        }

        private readonly System.Text.StringBuilder _areaSignature = new(512);

        /// <summary>
        /// 争夺区签名：上游地区代数 / 视角 / (所在地区, 归属半边) / 卡指纹。
        ///
        /// 半边用 `SeatForAreaHalf` 而不是 `ControllerId`：前者才是"这张卡画在哪半边"的唯一判定
        /// （控制者=0 时两者不同，用 `ControllerId` 会漏掉一次半边迁移）。
        /// </summary>
        private string SigAreaZone(System.Collections.Generic.List<CardInstance> areaZoneCards)
        {
            _fieldRanges.Clear();
            var sb = _areaSignature.Clear();
            sb.Append('a').Append(Gen(RebuildPart.Areas)).Append('/').Append(_viewSeat).Append('|');
            if (areaZoneCards != null)
            {
                foreach (var inst in areaZoneCards)
                {
                    // 过滤条件与 `RebuildAreaZoneCards` **同源**：只渲染玩家卡、必须能对应到一个地区槽位。
                    if (inst?.PlayerTemplate == null) continue;
                    if (string.IsNullOrEmpty(inst.ZoneDetailId)) continue;
                    sb.Append(inst.ZoneDetailId).Append('>').Append(SeatForAreaHalf(inst)).Append(':');
                    AppendCardSig(sb, inst, field: true);
                }
            }
            return FinishSignature(sb, _partSig.GetValueOrDefault(RebuildPart.AreaZone));
        }

        /// <summary>
        /// 秘社分区签名：视角 / 每座位 / 身份 / 模板 / 横置 / 角标。
        ///
        /// 秘社卡不走 `SetupCardUI`，角标是 `RebuildCouncils` 里单独补的 `CardBadges.ApplyFor`
        /// ⇒ 附属/封印数同样必须进签名（理由见 `AppendCardSig`）。
        /// </summary>
        private string SigCouncil(GameSnapshot snap)
        {
            var sb = new System.Text.StringBuilder(128);
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return sb.ToString();
            sb.Append('v').Append(_viewSeat).Append('|');
            for (int p = 1; p <= 2; p++)
            {
                sb.Append('P').Append(p).Append('{');
                var list = zone.GetZoneCards(CardZone.CouncilZone, p);
                if (list != null)
                {
                    foreach (var inst in list)
                    {
                        if (inst == null || inst.CouncilTemplate == null) continue;
                        sb.Append(inst.StableId).Append(':').Append(inst.UID).Append(':')
                          .Append(inst.CouncilTemplate.UID).Append(':').Append(inst.IsTransformed ? '1' : '0')
                          .Append(inst.IsTapped ? '1' : '0').Append(':');
                        AppendBadgeSig(sb, inst);
                        sb.Append(';');
                    }
                }
                if (snap.CoreAreaPlayers?.Contains(p) == true)
                {
                    sb.Append("core:").Append(snap.CoreRestMarks != null && snap.CoreRestMarks.TryGetValue(p, out var rest) ? rest : 0).Append(':');
                    foreach (var card in zone.GetZoneCards(CardZone.CoreZone, p))
                        sb.Append(card.UID).Append(':').Append(card.PlayerTemplate?.UID).Append(';');
                }
                sb.Append('}');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 附属/封印分区签名：**上游三区代数** + 每条的身份 / 宿主 / 宿主内序号 / 所在地区 / 朝向 / 横置 / 角标。
        ///
        /// 宿主内序号（`host.SealedCards` / `host.AttachedCards` 的下标）必须进签名：
        /// `LayoutAttachmentRelative` 按下标做"下延/上延"偏移，序号变了就得重排 —— 而卡本身可能一模一样。
        /// </summary>
        private string SigAttachSeal()
        {
            _fieldRanges.Clear();
            var sb = new System.Text.StringBuilder(192);
            sb.Append('a').Append(Gen(RebuildPart.Areas)).Append('.')
              .Append(Gen(RebuildPart.AreaZone)).Append('.')
              .Append(Gen(RebuildPart.Council)).Append('|');
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return sb.ToString();
            AppendAttachSealSig(sb, zone.GetZoneCards(CardZone.AttachedZone, 0));
            sb.Append('#');
            AppendAttachSealSig(sb, zone.GetZoneCards(CardZone.SealedZone, 0));
            return sb.ToString();
        }

        private void AppendAttachSealSig(System.Text.StringBuilder sb,
                                         System.Collections.Generic.List<CardInstance> list)
        {
            if (list == null) return;
            foreach (var inst in list)
            {
                if (inst == null || inst.PlayerTemplate == null) continue;
                // 宿主判定与 `RebuildAttachmentsAndSeals` 逐字一致（IsSeal 分支不能写成无条件取 SealedBy）。
                var host = inst.IsAttached ? inst.AttachedTo : (inst.IsSeal ? inst.SealedBy : null);
                int idx = 0;
                var hostList = inst.IsSeal ? host?.SealedCards : host?.AttachedCards;
                if (hostList != null) { int k = hostList.IndexOf(inst); if (k >= 0) idx = k; }
                sb.Append(host?.UID ?? "-").Append(':')
                  .Append(inst.IsSeal ? 'S' : 'A').Append(idx).Append(':')
                  .Append(inst.ZoneDetailId ?? "-").Append(':');
                if (inst.IsCovert) sb.Append(_matchClient.ClientZoneManager.CovertDisplayRank(inst)).Append(':');
                AppendCardSig(sb, inst, field: true);
            }
        }

        /// <summary>
        /// 分数区独立登记和释放地区卡，仅在本区内容或视角变化时刷新。
        /// </summary>
        private string SigScore()
        {
            _scoreKeys.Clear();
            var sb = new System.Text.StringBuilder(128);
            sb.Append(_viewSeat).Append('|');
            var zone = _matchClient?.ClientZoneManager;
            if (zone == null) return sb.ToString();
            for (int p = 1; p <= 2; p++)
            {
                sb.Append('P').Append(p).Append('{');
                var list = zone.GetZoneCards(CardZone.ScoreZone, p);
                if (list != null)
                {
                    foreach (var inst in list)
                    {
                        if (inst == null) continue;
                        int start = sb.Length;
                        if (inst.AreaTemplate != null)
                            sb.Append('R').Append(':').Append(inst.UID).Append(':')
                              .Append(inst.AreaTemplate.UID).Append(':')
                              .Append(AreaCardUI.ScoreDestroyed(inst) ? '1' : '0').Append(';');
                        else if (inst.PlayerTemplate != null) AppendCardSig(sb, inst);
                        else continue;
                        _scoreKeys[inst] = (start, sb.Length - start);
                    }
                }
                sb.Append('}');
            }
            return sb.ToString();
        }

        /// <summary>世界牌堆签名：只画卡背堆叠 + 数量（`WorldDeckZone.RefreshDisplay` 只读 `Count`）。</summary>
        private string SigWorldDeck()
            => "n" + (_matchClient?.ClientWorldDeckManager?.Count ?? 0).ToString();

        // ---------- 分区重放 ----------

        /// <summary>本份快照重放过的分区（诊断串）与跳过数。</summary>
        private readonly System.Text.StringBuilder _partTrace = new System.Text.StringBuilder();
        private int _partSkipped;

        /// <summary>
        /// 【7-1】本次重建**已经为哪些 uid 建过节点**（每份快照开始清空）。
        ///
        /// 取代 `RebuildInto` 原来的 `_cardUIMap.ContainsKey` 判重：改造前重建前整桌清空映射，
        /// 两者等价；分区化之后映射里可能残留别的区的旧节点，用映射判重会把卡误判成"已建过"而跳过。
        /// </summary>
        private readonly HashSet<string> _rebuiltUids = new();

        /// <summary>
        /// 【7-1·第二批】附属/封印分区**自己建过**的节点。
        ///
        /// 为什么需要记着：`RebuildAttachmentsAndSeals` 会把节点 AddChild 到**别人的容器**里
        /// （争夺区容器 / 秘社容器），而那几个容器的清空权属于 `AreaZone` / `Council` 分区。
        /// 当本分区在上游全跳过时单独重放（例：往已有宿主上结附一张新卡），没有任何人会清上一次的节点
        /// ⇒ 必须按这份引用列表自清。**绝不可整清容器**（里面还有 `AreaZone` 建的角色卡）。
        /// </summary>
        private readonly System.Collections.Generic.List<CardUI> _attachSealUis = new();

        /// <summary>签名比对：不一致（或强制全量 / 无历史）⇒ 需要重放。</summary>
        private bool PartDirty(RebuildPart part, string sig, bool forceAll)
        {
            if (forceAll) { _partSig[part] = sig; return true; }
            if (_partSig.TryGetValue(part, out var prev) && string.Equals(prev, sig, StringComparison.Ordinal))
                return false;
            _partSig[part] = sig;   // 先记后建：建的过程若抛异常，下一份快照不会因为"签名已存"而误跳过
            return true;
        }

        /// <summary>
        /// 记录"本分区这次真的重放了"，并把它的**代数 +1**。
        ///
        /// 🔴 代数必须在这里加、且每个重放路径都必须经过这里：下游签名读的是 `Gen(上游)`，
        /// 漏记一次 ⇒ 下游以为上游没动 ⇒ 继续用已被销毁的节点（第二批的依赖表见 `RebuildPart` 注释）。
        /// </summary>
        private void NotePart(RebuildPart part)
        {
            if (_partTrace.Length > 0) _partTrace.Append('+');
            _partTrace.Append(part);
            _partGen[part] = Gen(part) + 1;
        }

        /// <summary>第二批统一入口：签名一致 ⇒ 只计跳过；不一致 ⇒ 记账（含代数）并返回 `true` 让调用方重放。</summary>
        private bool BeginPart(RebuildPart part, string sig, bool forceAll)
        {
            if (!PartDirty(part, sig, forceAll)) { _partSkipped++; return false; }
            NotePart(part);
            return true;
        }

        /// <summary>手牌分区：`RebuildInto` 内部自清容器 → 只需在清之前把旧节点的映射摘掉。</summary>
        private void RebuildHandPart(RebuildPart part, int seat,
                                     System.Collections.Generic.List<CardInstance> list, bool forceAll)
        {
            var container = HandCtr(seat);
            if (container == null) return;
            var signature = SigHand(seat, list);
            if (!PartDirty(part, signature, forceAll)) { _partSkipped++; return; }
            NotePart(part);
            RebuildInto(container, list, seat, signature);
        }

        /// <summary>资产分区：容器是 `AssetCtr(seat)`，映射走 `_cardUIMap`。</summary>
        private void RebuildAssetPart(RebuildPart part, int seat,
                                      System.Collections.Generic.List<CardInstance> list, bool forceAll)
        {
            var container = AssetCtr(seat);
            if (container == null) return;
            _pileRanges.Clear();
            var signature = SigAsset(seat, list);
            if (!PartDirty(part, signature, forceAll)) { _partSkipped++; return; }
            NotePart(part);
            RebuildAssetsInto(container, list, seat + 1, signature);
        }

        /// <summary>
        /// 墓地分区：**双方一起判**。`GraveyardZone.Clear()` 是组件级、无法只清半张，
        /// 而墓地本就只有几毫秒 ⇒ 合并成一个分区，不为它单独设计"半清"。
        /// </summary>
        private void RebuildGraveyardPart(System.Collections.Generic.List<CardInstance> g1,
                                          System.Collections.Generic.List<CardInstance> g2, bool forceAll)
        {
            // 【2026-11-12】容器有效性守卫必须放在 `PartDirty` **之前**：原顺序是
            // `PartDirty → NotePart(记签名) → UnmapCardsIn(抛)`，一旦抛异常签名已被记为"已应用"，
            // 之后所有快照都会**跳过**墓地分区（≈ 墓地永久不刷新），且只要 `forceAll`（切视角）就再炸一次。
            // 失效时直接返回、不记签名 ⇒ 下一次重建还会重试（真被释放的情况仍可自重解析出场景节点）。
            if (_p1GraveZone == null || !GodotObject.IsInstanceValid(_p1GraveZone))
                _p1GraveZone = GetNodeOrNull<GraveyardZone>("Player1Area/GraveyardZone");
            if (_p2GraveZone == null || !GodotObject.IsInstanceValid(_p2GraveZone))
                _p2GraveZone = GetNodeOrNull<GraveyardZone>("Player2Area/GraveyardZone");
            if (_p1GraveZone == null || _p2GraveZone == null)
            {
                GD.PushWarning("[ArenaOl] 墓地容器缺失/已释放，本次跳过墓地分区（不记签名，下轮重试）");
                return;
            }
            _pileRanges.Clear();
            var first = SigGraveyard(g1, _graveSignatures[0]);
            var second = SigGraveyard(g2, _graveSignatures[1]);
            bool updateFirst = forceAll || first != _graveSignatures[0];
            bool updateSecond = forceAll || second != _graveSignatures[1];
            if (!updateFirst && !updateSecond) { _partSkipped++; return; }
            if (updateFirst) RebuildGraveyardInto(GraveZoneOf(1), g1, 0, first);
            if (updateSecond) RebuildGraveyardInto(GraveZoneOf(2), g2, 1, second);
            _graveSignatures[0] = first;
            _graveSignatures[1] = second;
            NotePart(RebuildPart.Graveyard);
        }

        private void ClearAllUI()
        {
            foreach (var pool in _handPools) pool.Clear();
            foreach (var pool in _gravePools) pool.Clear();
            System.Array.Clear(_handLayout);
            _areaLayout = default;
            _fieldRanges.Clear();
            _shownField.Clear();
            _scoreFaces.Clear();
            _scoreKeys.Clear();
            foreach (var hand in _shownHands) hand.Clear();
            foreach (var hand in _nextHandStamps) hand.Clear();
            _handRanges.Clear();
            _areaRoleGroups.Clear();
            _rowSizes.Clear();
            _directRows.Clear();
            _dirtyAreaRows.Clear();
            foreach (var pile in _shownPiles) pile.Clear();
            _pileRanges.Clear();
            _shownAttachments.Clear();
            // 清除手牌/墓地/地区动态节点（牌库/世界牌库由对应组件 Initialize 时自建/自清）
            foreach (var kv in _cardUIMap)
                if (kv.Value != null && GodotObject.IsInstanceValid(kv.Value)) kv.Value.QueueFree();
            _cardUIMap.Clear();
            foreach (var ui in _councilCardUIMap.Values)
            {
                if (!IsInstanceValid(ui)) continue;
                ui.CouncilDoubleClicked -= OnCouncilDoubleClicked;
                ui.GetParent()?.RemoveChild(ui);
                ui.QueueFree();
            }
            _councilCardUIMap.Clear();
            // 【2026-11-04·M1】墓地卡的节点由 `GraveyardZone.Clear()` 负责释放（它自己持有 `_graveyardCards`），
            // 这里只清映射 —— 同一次重建里两条路径各 QueueFree 一遍没有意义。
            _graveyardCardUIMap.Clear();
            // 【2026-11-04·M4】地区卡节点由 `AreaSlot`（槽位）与分数区容器各自释放，这里只清映射。
            _areaCardUIMap.Clear();
            // 【7-1·第二批】附件节点引用表一并作废：整桌清空之后它们全是死引用，
            // 留着只会在下一轮自清时做无用的 `IsInstanceValid` 遍历（更糟的是 Godot 对象 ID 可能被复用，
            // 按旧引用摘映射有误摘新节点的风险）。
            _attachSealUis.Clear();
            foreach (var slot in _areaSlots)
                if (slot != null && GodotObject.IsInstanceValid(slot))
                {
                    // 【7-1·第二批】先摘后销毁（理由见 `RebuildAreas` 里的同款注释）
                    var slotParent = slot.GetParent();
                    if (slotParent != null) slotParent.RemoveChild(slot);
                    slot.QueueFree();
                }
            _areaSlots.Clear();
        }

        private readonly (Control Parent, int Generation, Vector2 Size, int Count)[] _handLayout =
            new (Control, int, Vector2, int)[2];

        private void ArrangeAll()
        {
            ArrangeHandIfChanged(_p1Hand, RebuildPart.Hand1, 0);
            ArrangeHandIfChanged(_p2Hand, RebuildPart.Hand2, 1);
            ArrangeAreas();
        }

        private void ArrangeHandIfChanged(Control container, RebuildPart part, int index)
        {
            if (container == null) return;
            var layout = (container, Gen(part), container.Size, container.GetChildCount());
            if (_handLayout[index] == layout) return;
            ArrangeChildren(container);
            _handLayout[index] = layout;
        }

        private void ArrangeChildren(Control container)
        {
            if (container == null) return;
            var cards = new List<Control>();
            foreach (var child in container.GetChildren())
                if (child is CardUI c && GodotObject.IsInstanceValid(c)) cards.Add(c);

            // 【2026-10-19 回退】对手手牌与本方手牌同口径：逐张平铺（牌背占位由
            // `RebuildInto` 的 `IsHidden` 分支生成，`SetFace(false)` 打成卡背）。
            // 用户口径：「对手手牌区域的折叠效果不好 ⇒ 折叠UI回退」。
            CardLayoutHelper.LayoutCardsEvenly(container, cards);
        }

        /// <summary>
        /// 【2026-10】快照重建收尾：把所有卡 UI 的平滑目标（`TargetPosition`）同步到其**当前**全局位置。
        ///
        /// 为何需要这道统一兜底：
        ///  ① **旋转卡的枢轴项**：旋转 Control 的 transform origin = Position + pivot − R·pivot，
        ///     90° 时 GlobalPosition = Position + (120,20)。排版虽已用 CardLayoutHelper.SetSmoothTarget
        ///     （读实时 GlobalPosition）写对，但下面 ② 会让它立刻失效；
        ///  ② **联机独有的"排完卡之后再移槽位"**：ArrangeAll → ArrangeAreas 会再次写 `slot.Position/Size`，
        ///     卡片是槽位的子孙 ⇒ 全局坐标随之改变 ⇒ 排版瞬间写入的目标值变成**陈旧值**，
        ///     `CardUI._Process` 每帧 Lerp 会把整排卡拉回旧全局点（横置卡尤其明显）。
        /// 自锁后横置宿主与竖置附属都不再漂移，"宿主漂移、附属不动"的分离现象随之消失。
        ///
        /// 跳过正在拖拽的卡：其 `TargetPosition` 承担"拖拽取消后归位"的职责，不可覆盖。
        /// 仅每次快照重建后执行一次，O(n)，无每帧开销。
        /// </summary>
        /// <summary>【测试钩子·7-1b】直接跑一次平滑目标同步。
        /// 不能靠"推快照 + 泵帧"来测：快照应用被 `SnapshotApplicationQueue` 延迟，
        /// 期间 `CardUI._Process` 早把卡拉回静止位，旧口径也能蒙对（反向验证实测不红）。</summary>
        internal void SyncSmoothTargetsForTest() => SyncSmoothTargets();

        private void SyncSmoothTargets()
        {
            _syncedOrigins.Clear();
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (ui.IsDragging) continue;   // 拖拽中的卡由 CardUI.CancelDrag 负责归位
                // 【2026-11-06·B3】cat-2 折叠：目标是"宿主身上"这个排版之外的位置，
                // 不能被这里改回"当前位置"（否则位移消失，卡原地淡出）。
                if (ui.PinnedTargetPosition) continue;
                // 【2026-11-08·7-1b】🔴 **不能拿 `GlobalPosition` 当目标**：
                // 换区飞行期间"现在在哪"是半路位置、而"该停在哪"是排版结果。这份快照如果正好
                // 落在这张卡的飞行途中，而它所在分区因为数据没变被跳过重放（分区脏重建的常态），
                // 旧口径会把半路位置固化成终点 ⇒ 卡永久停在容器外。用户实测：
                // 「资产区的卡跑到对方手牌下方、地区内的卡也偶尔偏移，按 F1/F2 切视角后正常」。
                // 正解＝按"父容器当前变换 × 排版静止位"重算：容器被 `ArrangeAreas` /
                // `UpdateLayout` 挪过 ⇒ 目标跟着挪（本方法的原始职责）；卡在飞 ⇒ 完全不打扰。
                // 【2026-11-10·横置卡偏移根治】静止位是**视觉中心**，转 origin 必须走
                // `CardLayoutHelper.RestGlobalOrigin`（内含 `pivot − R·pivot` 项）。
                // 这里曾写 `ui.RestOwner.GetGlobalTransform() * rest`（rest 是 Position）⇒ 漏该项
                // ⇒ 横置/倒置卡的目标恒定偏左偏上，`_Process` 每帧拉过去，竖置卡却完全正常。
                if (ui.RestCenterLocal is Vector2 restCenter && ui.RestOwner != null
                    && GodotObject.IsInstanceValid(ui.RestOwner)
                    && ReferenceEquals(ui.GetParent(), ui.RestOwner))
                {
                    float deg = float.IsNaN(ui.RestRotationDeg) ? ui.RotationDegrees : ui.RestRotationDeg;
                    ui.TargetPosition = CardLayoutHelper.RestGlobalOrigin(ui, ui.RestOwner, restCenter, deg);
                    _syncedOrigins[ui] = ui.TargetPosition;
                }
                else if (ui.RestCenterLocal == null)
                {
                    // 未走过排版（附属/封印/折叠角标的自锁写法）⇒ 维持旧口径。
                    ui.TargetPosition = ui.GlobalPosition;
                }
                // 其余：有静止位但父节点已换（飞行层接管 / 换宿主）⇒ 停手，交给接管方。
            }
            foreach (var kv in _councilCardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                ui.TargetPosition = ui.LayoutOrigin();
            }
        }

        /// <summary>
        /// 诊断：抽样式打印最多 2 张横置卡的坐标三元组（Position / GlobalPosition / TargetPosition）。
        /// 正常应恒有 `GlobalPosition == TargetPosition`，且二者 ≈ `Position + 父容器全局 + (120,20)`（横置枢轴项）。
        /// 若 `GlobalPosition != TargetPosition`，说明仍有环节在排版之后改写了其中之一 ⇒ 横置卡还会漂移。
        /// </summary>
        /// <summary>
        /// 【取证日志】打印前两张"横置"卡的屏幕位置（2026-10 排查"横置后位置漂移"时加的）。
        ///
        /// 🔴 【2026-11-12·Web「派遣暗藏就卡死」根因】这里**直接插值了 `Vector2` 与 `float`**
        /// （`{ui.Position}` / `{ui.GlobalPosition}` / `{ui.TargetPosition}` / `{ui.RotationDegrees}`）。
        /// 向量与浮点的格式化都要取 `NumberFormatInfo.NumberDecimalSeparator`，在 browser-wasm 上
        /// **必崩**（`Aborted()` + `RuntimeError: unreachable`，`try/catch` 拦不住，
        /// 与 `Script/IO/WebSafeText.cs` 类头同一条 ICU 路径）。
        ///
        /// 为什么症状偏偏是"派遣暗藏就卡死"：本方法**每次重建都跑**，但非横置卡全被 `continue` 掉了 ——
        /// 只有真的存在横置卡时，那句 Print 才会执行。而派遣暗藏的 1 点费用正好要靠**横置一张资产**
        /// 来付（本作没有费用池，`GetAvailableMana` = 资产区未横置张数）⇒ 玩家第一次派遣暗藏，
        /// 恰好就是这条 Print **第一次真正执行**的时候。桌面端只是"格式化成功"，所以所有无头单测
        /// 与桌面联机都是绿的（同文件其余 `:F2` 都在开关分支里，唯独它没有开关）。
        ///
        /// 两处收口：① 归到 `--wp-animlog` 取证开关下（默认不跑）；② 数值一律走 `WebSafeText`。
        /// </summary>
        private void LogTappedCardSample()
        {
            if (!AnimLogEnabled) return;
            int printed = 0;
            foreach (var kv in _cardUIMap)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (!CardLayoutHelper.IsTapped(ui)) continue;
                GD.Print("[ArenaOl] 横置卡采样 " + (ui.Instance?.UID ?? "?")
                    + "：Pos=" + PosText(ui.Position)
                    + "，Global=" + PosText(ui.GlobalPosition)
                    + "，Target=" + PosText(ui.TargetPosition)
                    + "，Rot=" + Script.IO.WebSafeText.Int((int)ui.RotationDegrees));
                if (++printed >= 2) break;
            }
        }

        /// <summary>
        /// 【Web 红线】`Vector2` → 文本：**完全不经过浮点格式化**（取整后走 `WebSafeText.Int`）。
        /// 只用于日志；`{v}` 插值要取小数点分隔符，在 wasm 上会让整个进程 abort。
        /// </summary>
        private static string PosText(Vector2 v)
            => "(" + Script.IO.WebSafeText.Int((int)v.X) + "," + Script.IO.WebSafeText.Int((int)v.Y) + ")";

        // ==================== 操作输入（意图上行，含输入隔离） ====================
        // 输入隔离：联机下每个客户端进程只代表一个玩家（_viewSeat，由 AttachLauncher 传入）。
        //  1) 所有意图上行必须用本地玩家身份：DoPass/DoEndTurn 只允许 playerId == _viewSeat。
        //  2) 权威隔离在服务端：IntentHub.HandleIntent 强校验 intent.PlayerId == 连接映射(reportedPlayerId)，
        //     本进程即使误传对方玩家号，服务端也会以"越权"拒绝（双重防线，客户端校验是防呆，服务端校验是权威）。
        /// <summary>是否为本地玩家（本视角可操作的对象）。</summary>
        public bool IsLocalPlayer(int playerId) => playerId == _viewSeat;

        // ==================== 座位路由（唯一出口；调用点禁止直接摸 _seatClients） ====================

        /// <summary>取某座位对应的会话；未登记时回落到当前视角会话（纯联机模式只有一条连接）。</summary>
        private IMatchClientView SeatClient(int seat)
            => _seatClients.TryGetValue(seat, out var c) && c != null ? c : _matchClient;

        /// <summary>以指定座位身份上行一条意图：身份与**会话**同时切换，`finally` 复位。</summary>
        private bool SendIntentWithSeat(int seat, PlayerIntent.Kind kind, params string[] args)
        {
            if (PhaseInputLocked) return false;
            var client = SeatClient(seat);
            if (client == null) return false;
            int prev = _actingSeat;
            _actingSeat = seat;
            // 【测试观测·GUI 注入】记录上行意图（纯记录，不影响行为）。
            // 拖拽出牌用例要断言"松手后确实上行了 PlayCard"——这是输入链路被触达的确定性证据。
            // 单独记 PlayCard：后续自动让过（Pass）会把"最近一次意图"覆盖掉，不能用 LastIntent 判拖拽。
            _lastIntentKindForTest = kind;
            _lastIntentArg0ForTest = args != null && args.Length > 0 ? args[0] : null;
            _lastIntentArg1ForTest = args != null && args.Length > 1 ? args[1] : null;
            _intentSentCountForTest++;
            if (kind == PlayerIntent.Kind.PlayCard)
            {
                _playCardSentCountForTest++;
                _lastPlayCardUidForTest = args != null && args.Length > 0 ? args[0] : null;
                _lastPlayCardAreaUidForTest = args != null && args.Length > 1 ? args[1] : null;
            }
            try
            {
                var intent = client.SendIntentAs(seat, kind, args);
                if (kind == PlayerIntent.Kind.TapForMana && args?.Length > 0 && GodotObject.IsInstanceValid(_badgePeek))
                    _badgePeek.PreviewAssetTap(args[0], intent);
            }
            finally { _actingSeat = prev; }   // 同步发送，try/finally 足够（此处无异步续体）
            return true;
        }

        /// <summary>
        /// 【空格】让过 = **当前行动权玩家**让过，与当前视角无关。
        /// 行动权座位取自服务端快照（`GameSnapshot.PriorityPlayerId` → 投影 `ClientTurnManager`）；
        /// 取不到时退回当前视角座位（无行动权时服务端忽略，不会产生错误状态）。
        /// </summary>
        public bool PassAsPriority()
        {
            if (_matchClient == null) return false;
            if (PassBlockedByLocalModal("空格让过")) return false;
            var tm = _matchClient.ClientTurnManager;
            int seat = tm != null && tm.PriorityPlayerId > 0 ? tm.PriorityPlayerId : _viewSeat;
            return RequestManualPass(seat);
        }

        /// <summary>
        /// 【2026-11-08·6-1 第三轮】登记"这条请求由哪个座位作答"：`RequestId` → 座位，并给该座位未回包计数 +1。
        /// 座位是**请求的属性**，与当前视角无关；重复登记同一请求不会重复计数。
        /// </summary>
        private void TrackChoiceAnsweredSeat(Script.Net.ChoiceRequest request)
        {
            if (request == null) return;
            int seat = request.PlayerId > 0 ? request.PlayerId : _viewSeat;
            TrackChoiceSeatCore(_choiceSeatByRequestId, _unansweredChoiceBySeat, request.RequestId, seat);
        }

        /// <summary>
        /// 【2026-11-08】回包座位解析的**纯逻辑**（静态 ⇒ 可被单测直接行为验证）。
        /// 顺序：`RequestId` 登记 → 单值 `_pendingChoiceSeat` → 当前视角。
        /// 🔴 第一步是 6-1 第三轮的修复本体：热座两包并行时 `_pendingChoiceSeat` 已被后到那包覆盖，
        /// 只有按请求寻址才能把回包投回**请求所属**的会话。
        /// </summary>
        internal static int ResolveReplySeatCore(Script.Net.ChoiceResult result,
            Dictionary<string, int> seatByRequestId, int pendingSeat, int viewSeat)
        {
            if (result != null && !string.IsNullOrEmpty(result.RequestId) && seatByRequestId != null
                && seatByRequestId.TryGetValue(result.RequestId, out int bound) && bound > 0)
                return bound;
            return pendingSeat > 0 ? pendingSeat : viewSeat;
        }

        /// <summary>登记请求座位（纯逻辑版）：`RequestId`→座位，座位未回包计数 +1；同请求重复登记幂等。</summary>
        internal static void TrackChoiceSeatCore(Dictionary<string, int> seatByRequestId,
            Dictionary<int, int> unansweredBySeat, string requestId, int seat)
        {
            if (string.IsNullOrEmpty(requestId) || seat <= 0) return;
            if (seatByRequestId.TryGetValue(requestId, out int already) && already == seat) return;   // 幂等
            seatByRequestId[requestId] = seat;
            unansweredBySeat[seat] = (unansweredBySeat.TryGetValue(seat, out int n) ? n : 0) + 1;
        }

        /// <summary>结清请求（纯逻辑版）：返回"该座位是否已全部结清"。</summary>
        internal static bool SettleChoiceSeatCore(Dictionary<string, int> seatByRequestId,
            Dictionary<int, int> unansweredBySeat, string requestId, int seat)
        {
            if (!string.IsNullOrEmpty(requestId)) seatByRequestId.Remove(requestId);
            if (unansweredBySeat.TryGetValue(seat, out int n))
            {
                if (n <= 1) unansweredBySeat.Remove(seat);
                else unansweredBySeat[seat] = n - 1;
            }
            return !unansweredBySeat.ContainsKey(seat) || unansweredBySeat[seat] <= 0;
        }

        /// <summary>
        /// 【2026-11-08】回包该投给哪条会话：**先按 `RequestId` 查登记**，查不到才退回旧口径。
        /// 旧口径（单值 `_pendingChoiceSeat`）在热座两包并行时会把回包投错座位 —— 这是 6-1 第三轮
        /// "双方都选了、点了确定，但整局不推进"的根因。
        /// </summary>
        private int ResolveReplySeat(Script.Net.ChoiceResult result)
            => ResolveReplySeatCore(result, _choiceSeatByRequestId, _pendingChoiceSeat, _viewSeat);

        /// <summary>回包落地后结清登记：清 `RequestId` 映射、该座位未回包计数 -1；全清才释放"待答座位"。</summary>
        private void SettleChoiceAnswer(string requestId, int seat)
        {
            bool allSettled = SettleChoiceSeatCore(_choiceSeatByRequestId, _unansweredChoiceBySeat,
                requestId, seat);
            if (allSettled && _awaitingAnswerSeat == seat)
                _awaitingAnswerSeat = 0;   // 该座位**全部**请求都已交付
        }

        /// <summary>除 `exceptSeat` 之外，还有哪个座位挂着未回包的决策（0＝没有）。用于切视角安全阀。</summary>
        private int OtherSeatWithUnansweredChoice(int exceptSeat)
        {
            foreach (var kv in _unansweredChoiceBySeat)
                if (kv.Key != exceptSeat && kv.Value > 0) return kv.Key;
            return 0;
        }

        /// <summary>
        /// 【决策回包】必须以请求所属座位那条会话提交：服务端 `TryHandleResult` 校验
        /// "回包座位 == 请求座位"，不符则丢弃并继续等待（表现为对局卡死、倒计时不走）。
        /// 座位**按请求**解析（`ResolveReplySeat`），不能用单值字段 —— 热座下两包并行为常态。
        /// </summary>
        private void ReplyChoice(Script.Net.ChoiceResult result)
        {
            if (result == null) return;
            // 🔴 2026-11-08：座位**按请求**解析（`_choiceSeatByRequestId`），不能用单值 `_pendingChoiceSeat`。
            //    热座下两条请求并行时，后者会覆盖前者 ⇒ 前者回包投错会话 ⇒ 服务端 SeatMismatch 且不移除
            //    挂起 ⇒ 那条 Task 永不完成 ⇒ Task.WhenAll 卡住 ⇒ 原子锁不放 ⇒ 整局不推进、倒计时不走。
            int seat = ResolveReplySeat(result);
            var client = SeatClient(seat);
            if (client == null)
            {
                GD.PrintErr($"[ArenaOl] ⛔ 决策回包无对应会话（座位 {seat}），已丢弃：{result.RequestId}");
                return;
            }
            // 【A0】先登记再发：本地主机下回执可能在同一帧回来，晚登记就会漏掉"已接受"的划账。
            if (!string.IsNullOrEmpty(result.RequestId))
            {
                if (_awaitingChoiceAck.Count >= MaxAwaitingChoiceAck) _awaitingChoiceAck.Clear();
                _awaitingChoiceAck.Add(result.RequestId);
            }
            client.SendChoiceResult(result);
            SettleChoiceAnswer(result.RequestId, seat);   // 结清登记；该座位**全部**请求结清后才允许再次自动切视角
            if (_openingPickRequest != null && _openingPickRequest.RequestId == result.RequestId) ForgetOpeningPick();

            // 【2026-10-30·自动切视角的退场】这条决策是"借视角"过来答的 ⇒ 答完把视角还给原来那一方。
            // 不还的后果（本地热座）：开局两个座位的调度窗各自动切一次，答完停在后答的 P2 视角，
            // 而行动权在 P1 —— 玩家看着对手的场，拖牌却以 P2 身份上行，等于一进对局就错位。
            // 用 `CallDeferred` 而不是就地切：本方法常在某个窗口的回调里被调用，就地切会连锁释放该窗口。
            if (_autoSwitchBackSeat > 0 && _viewSeat == seat)
                Callable.From(TryRestoreAutoSwitchedView).CallDeferred();
        }

        /// <summary>
        /// 【2026-10-30】把"为作答而借出去的视角"还回去。**只在一帧后执行**，且遇到"还有别的决策窗挂着"
        /// 就暂缓（继续留在答者视角，等它答完的下一包再试）——避免与紧随其后的同座位连续请求来回拉锯。
        /// </summary>
        private void TryRestoreAutoSwitchedView()
        {
            int back = _autoSwitchBackSeat;
            if (back <= 0) return;
            if (back == _viewSeat) { _autoSwitchBackSeat = 0; return; }
            if (_awaitingAnswerSeat != 0) return;   // 还有别的决策在等 ⇒ 暂不还，等它答完再试
            _autoSwitchBackSeat = 0;
            if (!GodotObject.IsInstanceValid(this)) return;
            if (SwitchViewSeat(back))
                GD.Print($"[ArenaOl] 该决策已答完 → 视角切回 P{back}（原操作方）");
            else
                GD.PrintErr($"[ArenaOl] ⚠ 决策已答完但切不回 P{back}（该座位会话不可用）");
        }

        /// <summary>
        /// 【A0】服务端回执：`Ok` ⇒ 静默划账；`Ok == false` ⇒ 必须让玩家看见（`Stale` / `Invalid`）。
        ///
        /// 为什么这不改变手感：窗口在本回调到达**之前**就已经关了（`ChoicePromptPanel.Complete` 立即 `QueueFree`）。
        /// 回执只回答"刚才那次点击算不算数"，不参与关窗时机——这正是 P4′ 与旧 P4 的区别。
        ///
        /// 为什么不重开窗 / 不自动重发：重开等于允许对同一请求二次作答，而服务端只认第一包
        /// （超时后 `_pending` 已移除，第二包只会再收一个 `stale`）；自动重发在"回包其实已生效、
        /// 只是回执丢了"时会造成重复决策（同一张卡打两次）。
        ///
        /// `SeatMismatch` 不提示：那是"别人替这个请求作答"（本地双开 / 越权探针），不是本机玩家操作失败，
        /// 提示只会制造噪声（本地双开时每次替答都会弹一次）。
        /// </summary>
        private void OnClientChoiceAck(Script.Net.ChoiceAck ack)
        {
            if (ack == null) return;
            if (!string.IsNullOrEmpty(ack.RequestId)) _awaitingChoiceAck.Remove(ack.RequestId);
            if (ack.Ok) return;

            if (ack.Reason == Script.Net.ChoiceAck.SeatMismatch)
            {
                GD.Print($"[ArenaOl] 决策回包归属不符（不是本机操作），不提示：{ack.RequestId}");
                return;
            }

            ChoiceRejectNoticeCount++;
            LastChoiceRejectReason = ack.Reason;
            GD.PrintErr($"[ArenaOl] ⚠ 决策回包未被接受（{ack.Reason}）：{ack.RequestId} → 提示玩家重新操作");
            ShowChoiceRejectNotice(ack);
        }

        /// <summary>回包被拒的可见提示（与服务端拒绝意图共用同一个提示窗，同屏只留一个）。</summary>
        private void ShowChoiceRejectNotice(Script.Net.ChoiceAck ack)
        {
            CancelPassPrompt();
            if (_noticeWindow != null && GodotObject.IsInstanceValid(_noticeWindow) && !_noticeWindow.IsQueuedForDeletion()) return;
            _matchSettings?.YieldToMatch();
            _noticeWindowOpen = true;
            var ackNotice = new OnlineNoticeWindow();
            _noticeWindow = ackNotice;
            AddChild(ackNotice);
            ackNotice.OnClosed = () =>
            {
                _noticeWindowOpen = false;
                if (ReferenceEquals(_noticeWindow, ackNotice)) _noticeWindow = null;
            };
            ackNotice.Init(ack.Reason == Script.Net.ChoiceAck.Stale
                ? "这次操作没有及时到达服务器（可能已超时），请重新操作。"
                : "这次操作未被服务器接受，请重新操作。");
            WindowCenter.PopupCentered(ackNotice);
        }

        /// <summary>本地模态（效果选择/选目标/提示窗）期间禁止上行让过——空格与按钮共用同一判定。</summary>
        private bool PassBlockedByLocalModal(string what)
        {
            if (PhaseInputLocked || _passPrompt != null) return true;
            HealStaleLocalModalFlag();
            if (!_activationSelectionBusy && !_noticeWindowOpen && _choicesAwaitingPresentation.Count == 0) return false;
            GD.Print($"[ArenaOl] ⏸ {what}被本地模态吞掉（busy={_activationSelectionBusy} notice={_noticeWindowOpen}）→ 已提示并自愈检查");
            return true;
        }

        /// <summary>本地玩家让过。仅允许操作自己，越权忽略。</summary>
        public void DoPass(int playerId)
        {
            if (PassBlockedByLocalModal("让过")) return;
            if (_matchClient == null || !IsLocalPlayer(playerId)) return;   // 输入隔离：只操作本地玩家
            RequestManualPass(playerId);
        }

        /// <summary>本地玩家结束回合/让过推进阶段。仅允许操作自己，越权忽略。</summary>
        public void DoEndTurn(int playerId)
        {
            if (PassBlockedByLocalModal("结束回合")) return;
            if (_matchClient == null || !IsLocalPlayer(playerId)) return;   // 输入隔离：只操作本地玩家
            RequestManualPass(playerId);
        }

        // ==================== 自动让过 / 智能让过（2026-11-04） ====================
        // 判定全部委托 `AutoPassRule`（纯函数）；本节只做 UI 状态机、节流与意图上行。

        /// <summary>按钮栏激活态高亮色（与「建立资产/派遣暗藏」蒙版高亮同一档浅绿）。</summary>
        private static readonly Color AutoPassActiveColor = new Color(0.7f, 1f, 0.7f);

        /// <summary>下拉可选阶段：**排除调度步骤（Mulligan）** —— 那一步玩家必须自己选牌，不该被自动跳过。
        /// 免让过步骤（重置/恢复/移交先手）保留：它们是合法"让到这一步就停"的终点。</summary>
        private static readonly TurnManager.TurnPhase[] AutoPassPhases =
        {
            TurnManager.TurnPhase.StartReset,
            TurnManager.TurnPhase.StartPrepare,
            TurnManager.TurnPhase.StartDraw,
            TurnManager.TurnPhase.ActionFirst,
            TurnManager.TurnPhase.ActionSecond,
            TurnManager.TurnPhase.PreCombat,
            TurnManager.TurnPhase.CombatInvestigation,
            TurnManager.TurnPhase.CombatStrength,
            TurnManager.TurnPhase.CombatPower,
            TurnManager.TurnPhase.EndCleanup,
            TurnManager.TurnPhase.EndRecover,
            TurnManager.TurnPhase.EndPassTurn,
        };

        /// <summary>目标值 → 界面文案（阶段中文走 `TurnManager.GetPhaseDisplayName` 唯一口径）。</summary>
        public static string AutoPassTargetName(int target)
            => target switch
            {
                AutoPassRule.GameEndTarget => "游戏结束",
                AutoPassRule.DefaultTarget => "交移先手",
                _ => TurnManager.GetPhaseDisplayName((TurnManager.TurnPhase)target, 0),
            };

        /// <summary>
        /// 构建底部「让过」按钮栏（**运行时创建，不改 .tscn**）。
        ///
        /// 为什么搬家：原「让过」在 `ActionPanel`（宽 140px），而"直到 [阶段▾] 让过"横排最窄也要 ~250px，
        /// 塞不进去 ⇒ 按用户口径"空间不够就把所有按钮一起移到建立资产按钮附近"，
        /// 放在 `Player1Area` 的 y=234（手牌卡下沿 230 之下、与「建立资产/派遣暗藏」同一行）。
        ///
        /// 原 `ActionPanel/PassButton` **保留场景定义但隐藏**（不 reparent）：重挂节点在 `_Ready` 期
        /// 容易踩容器/生命周期问题，隐藏 + 新建一个等价按钮行为更确定，两者绑定同一个 `DoPass`。
        /// </summary>
        private void BuildPassActionBar()
        {
            var playerArea = GetNodeOrNull<Control>("Player1Area");
            if (playerArea == null)
            {
                GD.PrintErr("[ArenaOl] 找不到 Player1Area，自动让过按钮栏未创建");
                return;
            }
            if (playerArea.GetNodeOrNull<HBoxContainer>("PassActionBar") != null) return;   // 幂等（_Ready 只跑一次，防御重入）

            var legacyPass = GetNodeOrNull<Button>("ActionPanel/PassButton");
            if (legacyPass != null) legacyPass.Visible = false;   // 搬走后不留重影

            var bar = new HBoxContainer { Name = "PassActionBar" };
            // 层号走 `Layers`（禁写魔数）：与牌库/墓地面板同带（350）——
            // 高于卡牌本体(300~)与区域背景，低于拖拽层(400)，保证按钮永远点得到。
            bar.ZIndex = Script.UI.Layers.ZoneContainerPanel;
            bar.AddThemeConstantOverride("separation", 8);
            bar.Position = new Vector2(436, 234);
            bar.CustomMinimumSize = new Vector2(0, 58);
            bar.Size = new Vector2(792, 58);
            playerArea.AddChild(bar);

            // ① 无条件让过
            _passButton = new Button
            {
                Name = "PassButton",
                Text = "让过\n ",
                CustomMinimumSize = new Vector2(200, 58),
                ClipText = true,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                TooltipText = "让过（空格同效）",
            };
            _passButton.Pressed += () => DoPass(_viewSeat);
            UITheme.ApplyPrimaryButton(_passButton);
            _passButton.AddThemeFontSizeOverride("font_size", 21);
            _passButton.MouseDefaultCursorShape = CursorShape.PointingHand;
            MakeMouseOnly(_passButton);   // 【2026-12-04】不抢键盘焦点（否则空格让过被按钮吞掉）
            bar.AddChild(_passButton);

            // ② "直到 [阶段▾] 让过"：整组一个 PanelContainer，高亮单位＝整组
            _autoPassGroup = new PanelContainer
            {
                Name = "AutoPassGroup",
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                TooltipText = "启用后：只要自己持有行动权就自动让过，直到进入所选阶段（或游戏结束）。\n"
                            + "需要玩家做选择的窗口不会被跳过；再次点击右侧「让过」取消。",
            };
            var style = new StyleBoxFlat
            {
                BgColor = new Color(UITheme.Panel, 0.92f),
                BorderColor = UITheme.Border,
                ContentMarginLeft = 8,
                ContentMarginRight = 8,
                ContentMarginTop = 2,
                ContentMarginBottom = 2,
                CornerRadiusTopLeft = 6,
                CornerRadiusTopRight = 6,
                CornerRadiusBottomLeft = 6,
                CornerRadiusBottomRight = 6,
            };
            style.SetBorderWidthAll(1);
            _autoPassGroup.AddThemeStyleboxOverride("panel", style);
            bar.AddChild(_autoPassGroup);

            var hb = new HBoxContainer();
            hb.AddThemeConstantOverride("separation", 6);
            _autoPassGroup.AddChild(hb);

            var until = new Label { Text = "直到", VerticalAlignment = VerticalAlignment.Center };
            UITheme.ApplyBody(until);
            hb.AddChild(until);

            _autoPassPhasePicker = new OptionButton
            {
                Name = "AutoPassPhasePicker",
                CustomMinimumSize = new Vector2(140, ActionButtonHeight),
            };
            foreach (var phase in AutoPassPhases)
                _autoPassPhasePicker.AddItem(AutoPassTargetName((int)phase), (int)phase);
            _autoPassPhasePicker.AddItem(AutoPassTargetName(AutoPassRule.GameEndTarget), AutoPassRule.GameEndTarget);
            SelectAutoPassPickerItem(ViewAutoPass.PickerTarget);
            // 玩家改选阶段 ⇒ 记到**当前视角座位**名下（切走再切回来要还原同一项）
            _autoPassPhasePicker.ItemSelected += OnAutoPassPickerSelected;
            UITheme.ApplySelect(_autoPassPhasePicker);
            // 【2026-12-04】下拉同样会抢焦点：焦点在它上面时按空格＝展开下拉，而不是让过。
            MakeMouseOnly(_autoPassPhasePicker);
            hb.AddChild(_autoPassPhasePicker);

            _autoPassButton = new Button
            {
                Name = "AutoPassButton",
                Text = "让过",
                ToggleMode = true,
                CustomMinimumSize = new Vector2(64, ActionButtonHeight),
                TooltipText = "启用/取消自动让过（按左侧所选阶段为终点）",
            };
            _autoPassButton.Pressed += OnAutoPassButtonPressed;
            UITheme.ApplySecondaryButton(_autoPassButton, shellFeedback: true);
            MakeMouseOnly(_autoPassButton);
            hb.AddChild(_autoPassButton);

            // ③ 智能让过
            _smartPassButton = new Button
            {
                Name = "SmartPassButton",
                Text = "智能让过",
                ToggleMode = true,
                CustomMinimumSize = new Vector2(96, ActionButtonHeight),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                TooltipText = "启用后：有行动权且**没有任何可操作内容**（可发动的效果/能打出的手牌）时才自动让过。\n"
                            + "有任何可做的事就原地不动；需要玩家做选择的窗口不会被跳过；再次点击取消。",
            };
            _smartPassButton.Pressed += OnSmartPassButtonPressed;
            UITheme.ApplySecondaryButton(_smartPassButton, shellFeedback: true);
            MakeMouseOnly(_smartPassButton);
            bar.AddChild(_smartPassButton);

            bar.MoveToFront();   // 压在同一行的其它子节点之上（与手牌 y 不重叠，仅防御）
            RefreshAutoPassButtons();
            GD.Print("[ArenaOl] 让过按钮栏已建立（让过 / 直到▾让过 / 智能让过）");
        }

        /// <summary>点组内「让过」：当前视角座位已启用 ⇒ 取消；未启用 ⇒ 按当前下拉项启用。</summary>
        private void OnAutoPassButtonPressed()
        {
            if (ViewAutoPass.Target >= 0) { CancelAutoPass(); return; }
            int target = _autoPassPhasePicker != null && GodotObject.IsInstanceValid(_autoPassPhasePicker)
                ? _autoPassPhasePicker.GetSelectedId()
                : ViewAutoPass.PickerTarget;
            ActivateAutoPass(target);
        }

        /// <summary>下拉改选：记到**当前视角座位**名下（程序性刷新时忽略，见 `_syncingAutoPassPicker`）。</summary>
        private void OnAutoPassPickerSelected(long index)
        {
            if (_syncingAutoPassPicker) return;
            if (_autoPassPhasePicker == null || !GodotObject.IsInstanceValid(_autoPassPhasePicker)) return;
            int i = (int)index;
            if (i < 0 || i >= _autoPassPhasePicker.ItemCount) return;
            ViewAutoPass.PickerTarget = _autoPassPhasePicker.GetItemId(i);
        }

        /// <summary>
        /// 启用**当前视角座位**的自动让过。<paramref name="target"/> ＝ (int)TurnPhase 或
        /// <see cref="AutoPassRule.GameEndTarget"/>。目标就是当前阶段时**不启用**（否则点下去立刻"到达"、
        /// 玩家会以为是按钮坏了），只留一条日志。
        /// 与智能让过**互斥**（同一座位内）：同时只允许一种自动让过生效，避免"该让/不该让"两套判定打架。
        /// </summary>
        public void ActivateAutoPass(int target) => ActivateAutoPassForSeat(_viewSeat, target);

        /// <summary>按座位启用（Tick / 测试可指定座位；按钮永远走当前视角那个重载）。</summary>
        public void ActivateAutoPassForSeat(int seat, int target)
        {
            var st = AutoPassOf(seat);
            var tm = SeatClient(seat)?.ClientTurnManager;
            if (tm != null && AutoPassRule.IsAtPhase(tm.CurrentPhase, target))
            {
                GD.Print($"[ArenaOl] P{seat} 自动让过未启用：当前就在「{AutoPassTargetName(target)}」"
                       + "（请选择一个尚未到达的阶段，或「游戏结束」）");
                st.Target = -1;
                st.PickerTarget = target;
                RefreshAutoPassButtons();
                return;
            }

            st.Target = target;
            st.PickerTarget = target;
            // 终点坐标留到首个 Tick 才定位：启用这一刻会话/投影可能还没就绪，
            // 而 Tick 每帧都跑、拿到的是最新投影（定位只做一次，之后不再变）。
            st.ArmTurn = -1;
            st.ArmOrder = -1;
            // 播放中允许改设置，但首次发送留到解锁。此时选的终点按点击时的阶段定位。
            if (PhaseInputLocked && tm != null && !AutoPassRule.IsGameEndTarget(target))
                (st.ArmTurn, st.ArmOrder) = AutoPassRule.ArmTarget(tm.TurnCount, tm.CurrentPhase, target);
            st.Smart = false;
            st.LastSig = "";
            st.LastSentAtMs = 0;
            RefreshAutoPassButtons();
            GD.Print($"[ArenaOl] P{seat} 自动让过已启用 → 直到「{AutoPassTargetName(target)}」"
                   + "（有行动权即让过；需要玩家选择时自动暂停）");
        }

        /// <summary>关闭**当前视角座位**的自动让过（不动智能让过开关）。</summary>
        public void CancelAutoPass() => CancelAutoPassForSeat(_viewSeat);

        /// <summary>关闭智能让过（当前视角座位）。</summary>
        public void CancelSmartPass() => CancelSmartPassForSeat(_viewSeat);

        private void CancelAutoPassForSeat(int seat, bool refresh = true)
        {
            var st = AutoPassOf(seat);
            bool wasActive = st.Target >= 0;
            st.Target = -1;
            st.LastSig = "";
            if (refresh) RefreshAutoPassButtons();
            if (wasActive) GD.Print($"[ArenaOl] P{seat} 自动让过已取消");
        }

        private void CancelSmartPassForSeat(int seat, bool refresh = true)
        {
            var st = AutoPassOf(seat);
            bool wasActive = st.Smart;
            st.Smart = false;
            st.LastSig = "";
            if (refresh) RefreshAutoPassButtons();
            if (wasActive) GD.Print($"[ArenaOl] P{seat} 智能让过已取消");
        }

        /// <summary>两个座位全部关闭（对局结束 / 会话摘除时收口，避免残留状态贴到下一局）。</summary>
        private void CancelAllAutoPass()
        {
            for (int seat = 1; seat <= 2; seat++)
            {
                CancelAutoPassForSeat(seat, refresh: false);
                CancelSmartPassForSeat(seat, refresh: false);
            }
            RefreshAutoPassButtons();
        }

        /// <summary>点「智能让过」：切换当前视角座位的开关（启用时关掉该座位的自动让过，两者互斥）。</summary>
        private void OnSmartPassButtonPressed()
        {
            var st = ViewAutoPass;
            if (st.Smart) { CancelSmartPass(); return; }
            st.Smart = true;
            st.Target = -1;
            st.LastSig = "";
            st.LastSentAtMs = 0;
            RefreshAutoPassButtons();
            GD.Print($"[ArenaOl] P{_viewSeat} 智能让过已启用");
        }

        /// <summary>
        /// 按**当前视角座位**的两个开关刷新高亮、按钮态与下拉显示（唯一刷新点，别在别处各改一遍）。
        /// 切视角（F1/F2、决策窗自动切）也走这里 ⇒ 界面永远显示"当前看的这个人"的设置。
        /// </summary>
        private const int ActionButtonHeight = 42;
        private string _shownPassDestination;
        private bool _passWasRed;
        private bool _passNeedsReply;
        // 兼容尚未下发 PassDestination 的联机房间。新服的精确预告（含追加对抗）优先。
        internal static string PassLabelForSeat(GameSnapshot snap, int seat, List<string> skipped = null)
        {
            if (snap == null || seat is not (1 or 2) || snap.PriorityPlayerId != seat ||
                snap.ActionWindowLocked || snap.Stack?.Count > 0 || (snap.PassedSeatsMask & (1 << (seat - 1))) != 0 ||
                snap.Players?.Exists(p => p?.IsGameOver == true) == true) return null;
            string authoritative = snap.View?.ViewerPlayerId == seat ? snap.View.PassDestination : null;
            bool hasDestination = !string.IsNullOrEmpty(authoritative);
            if (hasDestination && skipped == null) return authoritative;
            var phase = (TurnManager.TurnPhase)snap.CurrentPhase;
            if (phase is TurnManager.TurnPhase.PreCombat or TurnManager.TurnPhase.CombatInvestigation
                or TurnManager.TurnPhase.CombatStrength or TurnManager.TurnPhase.CombatPower)
            {
                string nextContest = PreviewContests(snap, phase, skipped);
                // 追加势力对抗等情况以服务端为准，不能提前提示下一地区的跳过。
                if (hasDestination && authoritative != nextContest) skipped?.Clear();
                return hasDestination ? authoritative : nextContest;
            }
            if (hasDestination) return authoritative;
            TurnManager.TurnPhase? next = phase switch
            {
                TurnManager.TurnPhase.StartReset => TurnManager.TurnPhase.StartPrepare,
                TurnManager.TurnPhase.StartPrepare => TurnManager.TurnPhase.StartDraw,
                TurnManager.TurnPhase.StartDraw => TurnManager.TurnPhase.ActionFirst,
                TurnManager.TurnPhase.ActionFirst => TurnManager.TurnPhase.ActionSecond,
                TurnManager.TurnPhase.ActionSecond => snap.AreaCards?.Count > 0
                    ? TurnManager.TurnPhase.PreCombat : TurnManager.TurnPhase.EndCleanup,
                TurnManager.TurnPhase.EndCleanup => TurnManager.TurnPhase.EndRecover,
                _ => null
            };
            return next.HasValue ? TurnManager.GetPhaseDisplayName(next.Value) : null;
        }

        internal static bool PassShouldBeRed(GameSnapshot snap, int seat, string next)
        {
            if (string.IsNullOrEmpty(next) || snap == null) return false;
            var phase = (TurnManager.TurnPhase)snap.CurrentPhase;
            bool ownAction = snap.FirstPlayerId is 1 or 2 &&
                (phase == TurnManager.TurnPhase.ActionFirst && seat == snap.FirstPlayerId ||
                 phase == TurnManager.TurnPhase.ActionSecond && seat != snap.FirstPlayerId);
            return ownAction || next == "机动轮" || next.Contains("地区") || next.Contains("对抗")
                || next == "恢复步骤" || next == "移交先手" || next.Contains("下回合");
        }

        private void RefreshPassDestination(GameSnapshot snap)
        {
            if (!GodotObject.IsInstanceValid(_passButton)) return;
            // 同阶段交接优先权时，双方的预告可能都为空，按钮状态仍须在文案缓存之前更新。
            _passButton.Disabled = PhaseInputLocked || snap == null || snap.PriorityPlayerId != _viewSeat
                || snap.ActionWindowLocked || snap.Players?.Exists(p => p?.IsGameOver == true) == true;
            string next = PassLabelForSeat(snap, _viewSeat);
            bool red = PassShouldBeRed(snap, _viewSeat, next);
            bool needsReply = !string.IsNullOrEmpty(next) && snap.PassedSeatsMask == 0;
            if (_shownPassDestination == next && _passNeedsReply == needsReply && _passWasRed == red) return;
            _passWasRed = red;
            _passNeedsReply = needsReply;
            _shownPassDestination = next;
            UITheme.ApplyPrimaryButton(_passButton);
            _passButton.Text = "让过\n ";
            _passButton.TooltipText = "让过（空格同效）";
            _passButton.AddThemeFontSizeOverride("font_size", 16);
            foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            {
                if (_passButton.GetThemeStylebox(state) is not StyleBoxFlat original) continue;
                var fixedPadding = (StyleBoxFlat)original.Duplicate();
                fixedPadding.ContentMarginTop = fixedPadding.ContentMarginBottom = 2;
                fixedPadding.ContentMarginLeft = fixedPadding.ContentMarginRight = 5;
                _passButton.AddThemeStyleboxOverride(state, fixedPadding);
            }
            if (string.IsNullOrEmpty(next)) return;
            _passButton.Text = (needsReply ? "让过（双方让过后）" : "让过") + "\n→ " + next;
            _passButton.TooltipText = (needsReply ? "对方也让过后进入" : "让过后进入") + next + "（空格同效）";
            _passButton.AddThemeFontSizeOverride("font_size", next.Length > 8 ? 13 : 16);
            if (!red) return;
            foreach (var state in new[] { "normal", "hover", "pressed" })
            {
                if (_passButton.GetThemeStylebox(state) is not StyleBoxFlat original) continue;
                var style = (StyleBoxFlat)original.Duplicate();
                style.BgColor = new Color(state == "hover" ? "aa3543" : state == "pressed" ? "6f1b26" : "8f2634");
                style.BorderColor = UITheme.GoldBright;
                style.ContentMarginTop = style.ContentMarginBottom = 2;
                style.ContentMarginLeft = style.ContentMarginRight = 5;
                _passButton.AddThemeStyleboxOverride(state, style);
            }
        }

        private void RefreshAutoPassButtons()
        {
            var st = ViewAutoPass;
            bool auto = st.Target >= 0;
            RefreshPassDestination(_matchClient?.LastSnapshot);
            if (_autoPassGroup != null && GodotObject.IsInstanceValid(_autoPassGroup))
                _autoPassGroup.Modulate = auto ? AutoPassActiveColor : Colors.White;
            if (_autoPassButton != null && GodotObject.IsInstanceValid(_autoPassButton))
                _autoPassButton.ButtonPressed = auto;
            if (_autoPassPhasePicker != null && GodotObject.IsInstanceValid(_autoPassPhasePicker))
            {
                _autoPassPhasePicker.Disabled = auto || PhaseInputLocked;
                SelectAutoPassPickerItem(auto ? st.Target : st.PickerTarget);
            }
            if (_smartPassButton != null && GodotObject.IsInstanceValid(_smartPassButton))
            {
                _smartPassButton.ButtonPressed = st.Smart;
                _smartPassButton.Modulate = st.Smart ? AutoPassActiveColor : Colors.White;
            }
        }

        /// <summary>把下拉选中项切到 <paramref name="target"/>（只改显示，不回写任何状态）。</summary>
        private void SelectAutoPassPickerItem(int target)
        {
            if (_autoPassPhasePicker == null || !GodotObject.IsInstanceValid(_autoPassPhasePicker)) return;
            for (int i = 0; i < _autoPassPhasePicker.ItemCount; i++)
            {
                if (_autoPassPhasePicker.GetItemId(i) != target) continue;
                if (_autoPassPhasePicker.Selected == i) return;
                _syncingAutoPassPicker = true;
                try { _autoPassPhasePicker.Select(i); }
                finally { _syncingAutoPassPicker = false; }
                return;
            }
        }

        /// <summary>对局是否已结束（本机可判的两个来源：结算文字已展示 / 该座位投影 PlayerManager 已置结束）。</summary>
        private bool IsMatchOverForAutoPass(IMatchClientView client)
        {
            if (_matchResultShown) return true;
            var pm = client?.ClientPlayerManager;
            return pm != null && pm.IsGameOver;
        }

        /// <summary>检查手牌和基础行动之外的可用操作。</summary>
        private static bool HasOtherSmartPassAction(IMatchClientView client, GameViewSnap view, int seat)
        {
            if (view == null) return false;
            if (view.ActivatableUids?.Count > 0 || view.AdvancePlanUids?.Count > 0
                || view.AreaAbilities?.Any(ability => ability?.Activatable == true) == true)
                return true;

            if (!view.PlayLockedByStack)
            {
                if (view.CorePlayUids?.Count > 0 || view.AssetPlayUids?.Any(uid =>
                    view.AssetPlayBlockReasons?.ContainsKey(uid) != true) == true)
                    return true;

                var otherPlaySources = (view.GraveyardPlayUids ?? Enumerable.Empty<string>())
                    .Concat(view.SealedPlayUids ?? Enumerable.Empty<string>())
                    .Select(uid => client.ClientCardManager?.GetInstance(uid)).ToArray();
                if (AutoPassRule.HandHasPlayableCandidate(otherPlaySources, seat, client.ClientTurnManager,
                    client.ClientPlayerManager, card => ComputeClientCostMod(client, card),
                    card => view.PlayTargets?.FirstOrDefault(play => play.SourceUid == card.UID)?.MinimumPlayMana))
                    return true;
            }

            var zones = client.ClientZoneManager;
            if (view.PayableRevealUids?.Count > 0) return true;
            if (view.PayableRevealUids == null && client.ClientPlayerManager is { } players
                && view.BasicPaidRevealQuotes?.Values.Any(cost => cost >= 0 && cost <= players.GetAvailableMana(seat)) == true)
                return true;
            if (zones == null) return false;
            return zones.GetZoneCards(CardZone.AreaZone, seat).Concat(zones.GetZoneCards(CardZone.AttachedZone, seat))
                .Any(card => card.ControllerId == seat && !card.IsTapped
                    && ActivateEligibility.GetTapTemporaryManaAmount(card) > 0);
        }

        /// <summary>
        /// 每帧驱动（在快照泵之后调用）：**逐座位**推进，谁持行动权、谁开着，就替谁上行一次让过。
        ///
        /// 【2026-11-07】改成按座位而不是"只看当前视角"，原因：
        ///  · 单人热座下一个进程挂着两个座位的会话，F1/F2 只是"看谁"。若 Tick 只认 `_viewSeat`，
        ///    那么"给 P1 开了自动让过又切到 P2 看"就会让 P1 永远不让过（用户实测"失效"）；
        ///  · 更糟的是决策窗会自动切视角（`_autoSwitchBackSeat`），一次自动切视角就能打断自动让过。
        /// 只推进 `_seatClients` 里登记过的座位 —— 纯联机只登记本地那一条，行为与以前一致（**不会替对手让过**）。
        ///
        /// 三条不可动摇的约束（对每个座位各自成立）：
        ///  ① **到达目标阶段先收工**（与行动权无关）—— 玩家选"直到 X"就是要在 X 拿回操作权；
        ///  ② **需要玩家选择时不发**：本地决策模态 / 提示窗 / 服务端待回包一律跳过（`AutoPassRule.IsBlocked`）；
        ///  ③ **节流自愈**：同一状态签名（回合|阶段|地区|行动权）下最快 <see cref="AutoPassMinIntervalMs"/> 重发一次。
        ///     正常流程里"我让过 → 行动权转移"签名立刻变；只有服务端拒绝（原子锁/待回包）时签名不动，
        ///     这时靠节流按 1.2s 重试，既不会刷屏也不会永久卡住。
        /// </summary>
        private void TickAutoPass()
        {
            if (_matchClient == null) { CancelAllAutoPass(); return; }
            if (PhaseInputLocked || _passPrompt != null) return;

            // 本机没有任何座位开着 ⇒ 直接返回（绝大多数帧走这里，零开销）
            bool any = false;
            for (int seat = 1; seat <= 2 && !any; seat++)
                any = AutoPassOf(seat).Any;
            if (!any) return;

            // 【注意】这里**不能**调 `PassBlockedByLocalModal`：它在被阻塞时会打一条日志，
            // 而本方法每帧运行 ⇒ 模态持续几秒就是几百条刷屏。判据直接读同一批标志，语义等价；
            // 自愈仍走 `HealStaleLocalModalFlag`（只在真的残留时才打日志）。
            HealStaleLocalModalFlag();
            bool blocked = AutoPassBlocked();

            for (int seat = 1; seat <= 2; seat++)
            {
                // 只碰本机可控的座位（热座两位都登记；纯联机只有本地那一位）
                if (!_seatClients.TryGetValue(seat, out var client) || client == null) continue;
                var st = AutoPassOf(seat);
                if (!st.Any) continue;
                TickAutoPassForSeat(seat, client, st, blocked);
                if (_passPrompt != null) return;
            }
        }

        private bool AutoPassBlocked() => _activationSelectionBusy || _noticeWindowOpen ||
            _awaitingAnswerSeat != 0 || _choicesAwaitingPresentation.Count > 0;

        /// <summary>单座位的让过推进（Tick 的实体；判据与节流都在这里，状态落在 <paramref name="st"/>）。</summary>
        private void TickAutoPassForSeat(int seat, IMatchClientView client, AutoPassSeatState st, bool blocked, bool confirmed = false)
        {
            var tm = client.ClientTurnManager;
            if (tm == null) return;

            // ① 到达（或越过）目标阶段 —— 与行动权无关
            if (st.Target >= 0 && !AutoPassRule.IsGameEndTarget(st.Target))
            {
                // 终点坐标首次在这里定位：用最新投影把"下拉所选阶段"翻成（回合号, 步骤序）。
                if (st.ArmOrder < 0)
                {
                    var arm = AutoPassRule.ArmTarget(tm.TurnCount, tm.CurrentPhase, st.Target);
                    st.ArmTurn = arm.Turn;
                    st.ArmOrder = arm.Order;
                }
                if (AutoPassRule.HasReachedTarget(tm.TurnCount, tm.CurrentPhase, st.ArmTurn, st.ArmOrder))
                {
                    int reached = st.Target;
                    GD.Print($"[ArenaOl] P{seat} 自动让过：已到达「{AutoPassTargetName(reached)}」→ 自动关闭"
                           + $"（当前 第{tm.TurnCount}回合/{tm.CurrentPhase}，终点 第{st.ArmTurn}回合/序{st.ArmOrder}）");
                    CancelAutoPassForSeat(seat);
                    return;
                }
            }

            // ② 对局结束
            if (IsMatchOverForAutoPass(client))
            {
                CancelAutoPassForSeat(seat);
                CancelSmartPassForSeat(seat);
                return;
            }

            // ③ 行动权与可操作内容（全部取**这个座位自己那条会话**的投影：
            //    手牌/合法性投影都是按座位下发的，用当前视角的那份会算到别人手上）
            var snapshot = client.LastSnapshot;
            bool hasPriority = tm.PriorityPlayerId == seat;
            blocked |= snapshot?.PendingInput != null || snapshot?.ActionWindowLocked == true;

            bool should;
            if (st.Target >= 0)
            {
                should = AutoPassRule.ShouldAutoPass(tm.TurnCount, tm.CurrentPhase,
                    st.ArmTurn, st.ArmOrder, hasPriority, blocked, false);
            }
            else
            {
                if (!hasPriority || blocked) return;

                var view = snapshot?.View;
                var top = client.ClientStackManager?.Top;
                bool ownStackTop = top?.ControllerId == seat;
                bool advancesToEmptyContest = top == null && snapshot?.NextContestHasNoAttributes == true;
                bool hasOtherAction = HasOtherSmartPassAction(client, view, seat);
                var cpm = client.ClientPlayerManager;
                var hand = client.ClientZoneManager?.GetZoneCards(CardZone.Hand, seat);
                bool hasPlayable = view?.PlayLockedByStack != true && AutoPassRule.HandHasPlayableCandidate(
                    hand, seat, tm, cpm, inst => ComputeClientCostMod(client, inst),
                    inst => view?.PlayTargets?.FirstOrDefault(play => play.SourceUid == inst.UID)?.MinimumPlayMana);
                // 【2026-11-05】基础行动也算可操作内容：次数走**快照投影**（服务端权威计数，
                // 客户端复现不出来）；未收到投影时查询侧按"还有次数"处理（保守，不替玩家跳过）。
                bool hasBasicAction = AutoPassRule.HasBasicActionContent(
                    hand, seat, tm, cpm,
                    hasEstablishCharge: cpm == null || cpm.HasEstablishAssetChargeProjected(seat),
                    hasCovertCharge: cpm == null || cpm.HasDeployCovertChargeProjected(seat),
                    deployCovertBlocked: cpm != null && cpm.IsDeployCovertBlockedProjected(seat));
                should = AutoPassRule.ShouldSmartPass(hasPriority, blocked, false, view != null,
                    hasOtherAction, hasPlayable, hasBasicAction, tm.CurrentPhase, ownStackTop, advancesToEmptyContest,
                    view?.PassBeforeNextContest);
            }
            if (!should) return;

            // 免让过步骤（重置 / 恢复 / 移交先手）在堆叠为空时由服务端**自己推进**，上行让过没有意义：
            // 服务端会把它记进本步骤的让过节拍，反倒可能让"双方都让过"提前成立。堆叠非空时仍需正常让过。
            if (TurnManager.IsAutoAdvanceStep(tm.CurrentPhase)
                && (client.ClientStackManager == null || client.ClientStackManager.Entries.Count == 0))
                return;

            // ④ 节流
            ulong now = Time.GetTicksMsec();
            int areaNo = snapshot?.CombatAreaNo ?? 0;
            string sig = $"{tm.TurnCount}|{(int)tm.CurrentPhase}|{areaNo}|{tm.PriorityPlayerId}";
            if (sig == st.LastSig
                && (double)(now - st.LastSentAtMs) < AutoPassMinIntervalMs) return;
            if (!confirmed && TryPromptPass(seat, automatic: true)) return;
            st.LastSig = sig;
            st.LastSentAtMs = now;

            if (!SendAutoPassAs(seat)) return;
            AutoPassSentCountForTest++;
            LastAutoPassSeatForTest = seat;
            GD.Print($"[ArenaOl] P{seat} {(st.Target >= 0 ? "自动让过" : "智能让过")}："
                   + $"阶段={tm.CurrentPhase} 行动权=P{tm.PriorityPlayerId} → 上行让过");
        }

        /// <summary>
        /// 自动让过上行：座位必须**本进程可控**（`_seatClients` 登记过的会话），
        /// 但**不要求等于当前视角** —— 热座下 P1 开着、你在看 P2，也要替 P1 让过。
        /// 阻塞判定已由 Tick 统一算过（`blocked`），这里不再重复（避免每帧刷日志）。
        /// 纯联机时 `_seatClients` 只有本地座位 ⇒ 不可能替对手让过。
        /// </summary>
        private bool SendAutoPassAs(int seat)
        {
            if (!_seatClients.TryGetValue(seat, out var client) || client == null) return false;
            return SendIntentWithSeat(seat, PlayerIntent.Kind.Pass);
        }

        // ---- 测试观测（GUI 注入：只读状态 + 主动泵一次） ----
        public bool AutoPassActiveForTest => ViewAutoPass.Target >= 0;
        public int AutoPassTargetForTest => ViewAutoPass.Target;
        public bool SmartPassActiveForTest => ViewAutoPass.Smart;
        /// <summary>按座位读状态（隔离用例要断言"另一座位那份没被带动"）。</summary>
        public bool AutoPassActiveForSeatForTest(int seat) => AutoPassOf(seat).Target >= 0;
        public int AutoPassTargetForSeatForTest(int seat) => AutoPassOf(seat).Target;
        public bool SmartPassActiveForSeatForTest(int seat) => AutoPassOf(seat).Smart;
        /// <summary>最近一次自动上行是替哪个座位发的（0 = 还没发过）。</summary>
        public int LastAutoPassSeatForTest { get; private set; }
        /// <summary>自动/智能让过实际上行过的次数（不含玩家点按钮）。</summary>
        public int AutoPassSentCountForTest { get; private set; }
        public void TickAutoPassForTest() => TickAutoPass();

        // ==================== 联机拖拽落点判定 + 意图上行 ====================

        /// <summary>切换派遣/资产蒙版模式。再次点击同按钮退出蒙版。</summary>
        private void ToggleMask(MaskMode mode)
        {
            if (mode == MaskMode.None) return;

            // 再次点击同一个按钮 ⇒ 退出（走统一出口，三处视觉一起复位）
            if (_maskMode == mode) { ExitOnlineMask("再次点击同一按钮"); return; }

            // 【2026-12-04·用户报障】本地模态期间**不装填**（与拖拽 `OnLocalHandCardDragEnded` 同口径）：
            // 旧实现这里没有任何拦截 ⇒ 提示窗/选择窗/待播表现期间点按钮仍会把蒙版装起来，
            // 提示窗压在选择窗下面，等窗关掉才"冒出来"，看起来就像"点击没反应、稍后自己弹出"。
            if (_noticeWindowOpen || _activationSelectionBusy || _choicesAwaitingPresentation.Count > 0)
            {
                GD.Print($"[ArenaOl] 蒙版未进入（P{_viewSeat} {mode}）：本地模态期间"
                       + $"（notice={_noticeWindowOpen} busy={_activationSelectionBusy} "
                       + $"pending={_choicesAwaitingPresentation.Count}）");
                return;
            }

            // 【2026-11-07·用户口径】进入前先过**权威门禁**（与服务端同一份 `TurnManager.CanEnterBasicActionMask`
            // + 本步骤剩余次数）。不满足就不进入：否则会出现"提示窗亮着、手牌高亮着，但拖上去必被服务端拒"
            // 的假激活状态——这正是用户反馈"执行后没取消干净"的同一类问题。
            if (!CanDoBasicActionNow(mode, out string why))
            {
                GD.Print($"[ArenaOl] 蒙版未进入（P{_viewSeat} {mode}）：{why}");
                // 【2026-12-04·用户口径】被拦必须给提示（与卡牌拦截同款弹窗、同一套说法），
                // 不再"只打日志、界面毫无反应"。文案形如「不能建立资产：现在没有行动权（…）」，
                // 与 `不能打出「卡名」：<原因>` 同一句式（原因串本身就是 `CheckPlayCardGate` 那几句）。
                ShowNoticeWindow($"不能{BasicActionName(mode)}：{why}");
                return;
            }

            _maskMode = mode;
            // 【2026-12-04】记"步骤签名"：装填时是哪个回合/阶段/行动权座位。
            // 守卫逐帧比对，任何一项变化即作废 ⇒ 即使快照被表现推迟、被队列合并掉中间态，
            // 蒙版也不可能跨步骤活下来（这是"稍后才弹出提示"的另一条根因路径）。
            StampMask(mode);
            // 【2026-11-07·用户口径】重新进入 ⇒ 作废上一次上行的回执兜底（迟到的旧回执不许关新蒙版）
            _maskUplinkIntentId = null;
            // 按钮高亮：**两个按钮一起刷**（对齐单机 UpdateActionButtons）。
            // 【2026-10 修复】原先只刷被点击的那个按钮 ⇒ 先点"派遣暗藏"再点"建立资产"时两按钮同时高亮。
            UpdateOnlineActionButtons();
            // 进入蒙版即清除残留的手牌拖拽目标高亮（对齐单机 EnterMask → ClearDragTargetHighlights），
            // 避免建立资产/派遣暗藏拖拽时旧黄色高亮残留。
            ClearHandDragTargetHighlights();
            ApplyOnlineMaskDragGate();   // 按新蒙版刷新手牌"可拖起"资格 + 灰/绿蒙版视觉（对齐单机 RefreshHandMask）
            // 【2026-11-07】三层视觉：提示窗 + 落点描边（进入显示 / 退出隐藏，与上面的手牌蒙版同源）
            SyncMaskGuides();
            GD.Print($"[ArenaOl] 蒙版模式 => {_maskMode}（{(_maskMode == MaskMode.DeployCovert ? "请拖手牌到己方争夺区" : "请拖出手牌建立资产")}）");
        }

        /// <summary>基础行动的中文名（提示文案用；显式 switch 不走 `Enum.ToString()` 的反射）。</summary>
        private static string BasicActionName(MaskMode mode)
            => mode == MaskMode.EstablishAsset ? "建立资产" : "派遣暗藏";

        // ==================== 蒙版「步骤签名」：跨步骤一律作废 ====================
        // 【2026-12-04·用户报障】为什么需要：蒙版守卫 `CanDoBasicActionNow` 读的是**客户端投影**，
        // 而投影会被"表现未播完/决策窗未开"推迟应用（`TickSnapshotAndChoices` 直接 return），
        // 队列还会合并快照 ⇒ 中间态的"行动权已转交"可能整段看不到。
        // 于是出现过：在**旧投影**（还以为轮到自己）上装了蒙版，等投影跳回"又是我的行动步骤"时
        // 守卫判定合法 ⇒ 蒙版活了下来，提示窗在你"获得行动权"的那一刻才被看见。
        // 解：装填时把 (回合, 阶段, 先手, 行动权) 记成签名，守卫逐帧比对 —— 只要这一组变过，
        // 就说明"你装填时的那一步"已经结束，蒙版必须作废（宁可让玩家重点一次，也不许事后补弹）。
        private readonly bool[] _maskStampValid = new bool[2];
        private readonly int[] _maskStampTurn = new int[2];
        private readonly int[] _maskStampPhase = new int[2];
        private readonly int[] _maskStampFirst = new int[2];
        private readonly int[] _maskStampPriority = new int[2];

        private void StampMask(MaskMode mode)
        {
            int si = _viewSeat == 2 ? 1 : 0;
            var tm = _matchClient?.ClientTurnManager;
            _maskStampValid[si] = mode != MaskMode.None && tm != null;
            if (!_maskStampValid[si]) return;
            _maskStampTurn[si] = tm.TurnCount;
            _maskStampPhase[si] = (int)tm.CurrentPhase;
            _maskStampFirst[si] = tm.FirstPlayerId;
            _maskStampPriority[si] = tm.PriorityPlayerId;
        }

        /// <summary>装填时的步骤签名是否仍然成立（没有签名 ⇒ 视为成立，交给常规门禁判）。</summary>
        private bool MaskStampStillValid()
        {
            int si = _viewSeat == 2 ? 1 : 0;
            if (!_maskStampValid[si]) return true;
            var tm = _matchClient?.ClientTurnManager;
            if (tm == null) return true;   // 投影整块没了：不据此关蒙版（与 `CanDoBasicActionNow` 的"算不准就放行"同口径）
            return _maskStampTurn[si] == tm.TurnCount
                && _maskStampPhase[si] == (int)tm.CurrentPhase
                && _maskStampFirst[si] == tm.FirstPlayerId
                && _maskStampPriority[si] == tm.PriorityPlayerId;
        }

        private void ClearMaskStamp()
        {
            int si = _viewSeat == 2 ? 1 : 0;
            _maskStampValid[si] = false;
        }

        /// <summary>
        /// 【2026-11-07·用户口径】此刻还能不能做"这一种"基础行动（派遣暗藏 / 建立资产）。
        /// 判据**与服务端同一份**，不另立一套：
        ///   ① `TurnManager.CanEnterBasicActionMask`：对局未结束 + 堆叠为空 + 有行动优先权 + 落在自己那一半行动步骤；
        ///   ② 本步骤该基础行动的剩余次数（快照投影；未下发时按"还有"保守放行）。
        /// 投影还没就绪（`_matchClient` / `turnManager` 为空）一律**放行** —— 绝不因为"算不准"关掉玩家的蒙版。
        /// `reason` 直接取服务端那套**卡牌拦截同款**文案（`CanEnterBasicActionMask(playerId, out reason)`）。
        /// </summary>
        private bool CanDoBasicActionNow(MaskMode mode, out string reason)
        {
            reason = null;
            if (mode == MaskMode.None) return true;

            var tm = _matchClient?.ClientTurnManager;
            if (tm == null) return true;
            if (!tm.CanEnterBasicActionMask(_viewSeat, out reason))
            {
                if (string.IsNullOrEmpty(reason))
                    reason = "当前不在可进行基础行动的时点（非自己行动步骤 / 堆叠非空 / 对局已结束）";
                return false;
            }

            var cpm = _matchClient.ClientPlayerManager;
            if (cpm != null)
            {
                bool hasCharge = mode == MaskMode.EstablishAsset
                    ? cpm.HasEstablishAssetChargeProjected(_viewSeat)
                    : cpm.HasDeployCovertChargeProjected(_viewSeat);
                if (!hasCharge)
                {
                    reason = mode == MaskMode.EstablishAsset ? "本步骤的「建立资产」次数已用完" : "本步骤的「派遣暗藏」次数已用完";
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 【2026-11-07·用户口径】蒙版守卫：**每帧**确认"这次基础行动还能不能做"，不能做就完整退出。
        ///
        /// 为什么需要：蒙版只在 4 个地方退出（两个非法落点 + 两个成功上行 + 再点按钮），
        /// 而下面这些"行为"发生时它一直亮着 —— 用户反馈的"执行行为后状态没取消"就是它们：
        ///   · 让过 / 结束回合（行动权转交）→ 不再是自己的行动步骤；
        ///   · 阶段推进 / 对手动作 / 结算（服务端推快照）；
        ///   · 本步骤次数被用掉（含被别的路径消耗）；
        ///   · 有东西进了堆叠（回答响应 / 发动能力 / 出牌）；
        ///   · 对局结束。
        /// 全部收敛在 `CanDoBasicActionNow` 一处判定，避免"每加一个动作就要补一次退出"。
        /// 只在蒙版开启时执行（一个布尔判断的成本），不影响常态帧。
        /// </summary>
        private void TickMaskGuard()
        {
            if (_maskMode == MaskMode.None)
            {
                // 【2026-12-04·视觉兜底】状态已经关了、提示窗却还亮着（历史遗留 / 异步收尾撞车）⇒ 一律收掉。
                // 提示窗是"关不掉"的只读窗（`_closable=false`），一旦漏关玩家只能重开对局。
                HideMaskHint();
                return;
            }
            if (!CanDoBasicActionNow(_maskMode, out string reason)) { ExitOnlineMask(reason); return; }
            // 【2026-12-04】步骤签名作废：装填时的那一步已经过去（回合/阶段/先手/行动权任一变化）。
            if (!MaskStampStillValid()) ExitOnlineMask("跨步骤作废（步骤签名已变）");
        }

        /// <summary>测试观测/注入：手动泵一次蒙版守卫（headless 无帧循环）。</summary>
        public void TickMaskGuardForTest() => TickMaskGuard();

        // ==================== 【诊断·2026-11-12】`--wp-covert` ====================
        // 目的：给"Web 版派遣暗藏就卡死"造一个**无点击**入口。
        // 派遣暗藏只能靠拖拽触发，无头浏览器 + CDP 点不出精确拖拽，而这条缺陷只在浏览器里出现
        // ⇒ 没有自动动作就永远拿不到现场日志。默认关闭，正常游玩零开销（一次静态布尔判断）。
        //
        // 🔴 刻意**不**自己拼 `SendPlayIntent`：必须走 `ToggleMask` + `OnLocalHandCardDragEnded`，
        // 那才是玩家真实走的路（落点判定 / 蒙版退出 / 上行 intent 全在里面）。
        // 排查完可整段删掉（连同 `WebPerfParams` 的 `covert` 分支）。

        /// <summary>0=等待时机；1=已进蒙版等落点；2=已上行；3=完成（不再进入）。</summary>
        private int _covertProbeStage;

        /// <summary>门禁明细日志的节流时间戳（只在 `--wp-covert` 下用）。</summary>
        private ulong _covertProbeDiagMs;

        /// <summary>
        /// 【临时诊断】逐 tick TRACE 的截止时刻（毫秒）。只在 `--wp-covert` 窗口内非零：
        /// wasm abort 是进程级中止，`[帧内异常]` 那条 catch 根本轮不到，唯一的线索就是
        /// "最后一条 `[TRACE] T xxx`" —— 它直接指出冻在哪一个 tick。
        /// </summary>
        private ulong _covertProbeTraceUntilMs;

        /// <summary>【临时诊断】上一次强制让过的时间戳（推进步骤用，1.2s 节流）。</summary>
        private ulong _covertProbePassMs;

        private void TickCovertProbe()
        {
            // 🔴 这里**不能**再按 `_covertProbeStage >= 3` 早退：探针派完一次就撒手不管的话，
            // 行动权会一直压在它手上，对手（另一侧探针）永远轮不到 —— 实测把整局钉死在
            // `ActionFirst 优先权=2`，"对手派遣暗藏"这条路径根本复现不出来。
            // 派完之后仍然要走下面的"让过推进"，只是不再进入蒙版（`canDeployNow` 会被置 false）。
            if (!global::WebPerfParams.CovertProbe) return;
            if (_matchClient == null || _areaSlots == null || _areaSlots.Count == 0) return;

            var tm = _matchClient.ClientTurnManager;
            var cpm = _matchClient.ClientPlayerManager;
            bool canEnter = tm != null && tm.CanEnterBasicActionMask(_viewSeat);
            var phase = tm != null ? tm.CurrentPhase : global::TurnManager.TurnPhase.StartReset;
            bool isAction = phase == global::TurnManager.TurnPhase.ActionFirst
                         || phase == global::TurnManager.TurnPhase.ActionSecond;
            int mana = cpm != null ? cpm.GetAvailableMana(_viewSeat) : 0;
            bool hasCharge = cpm != null && cpm.HasDeployCovertChargeProjected(_viewSeat);

            // 【门禁明细】每 2s 一行，一次看清是哪一个条件在挡。全部数字走 WebSafeText.Int
            // （负数/浮点格式化在 wasm 上会 abort，见 `WebSafeText` 类头）。
            ulong nowMs = Time.GetTicksMsec();
            if (nowMs - _covertProbeDiagMs >= 2000)
            {
                _covertProbeDiagMs = nowMs;
                GD.Print("[COVERT-PROBE] 门禁 视角=" + Script.IO.WebSafeText.Int(_viewSeat)
                    + " 操作者=" + Script.IO.WebSafeText.Int(_actingSeat)
                    + " 阶段=" + phase
                    + " 可进步骤=" + (canEnter ? "1" : "0")
                    + " 行动阶段=" + (isAction ? "1" : "0")
                    + " 费用=" + Script.IO.WebSafeText.Int(mana)
                    + " 次数=" + (hasCharge ? "1" : "0")
                    + " 阶段号=" + (int)_covertProbeStage);
            }

            if (_viewSeat != _actingSeat) return;                       // 热座/多座位：只操作当前操作者
            if (tm == null) return;

            // 【① 无人值守的模态自清】提示窗（服务端拒绝回执等）会吞掉后续拖拽 ——
            // `OnLocalHandCardDragEnded` 第一行就 `if (_noticeWindowOpen) return`。
            // 现场没有玩家点「关闭」，所以探针必须自己关，否则整局再也发不出任何动作。
            if (_noticeWindowOpen)
            {
                if (_noticeWindow != null && GodotObject.IsInstanceValid(_noticeWindow)) PopupTransition.Close(_noticeWindow, free: true);
                _noticeWindow = null;
                _noticeWindowOpen = false;
                GD.Print("[COVERT-PROBE] 已自动关闭提示窗（无人值守，它会吞掉后续拖拽）");
            }

            // 【②-a 开局调度】`Mulligan` 阶段不认 `Pass`（实测连发 8 次，阶段一动不动）：
            // 必须上报 `MulliganReport` 才算"我准备好了"。无人值守 ⇒ 一律"不换牌"。
            if (phase == global::TurnManager.TurnPhase.Mulligan)
            {
                if (nowMs - _covertProbePassMs >= 1500)
                {
                    _covertProbePassMs = nowMs;
                    bool ok = SendIntentWithSeat(_viewSeat, PlayerIntent.Kind.MulliganReport);
                    GD.Print("[COVERT-PROBE] 开局调度：上报「不换牌」→ " + (ok ? "已上行" : "无可用会话"));
                }
                return;
            }

            // 【② 推进步骤】`--wp-autopass` 并不是 `WebPerfParams` 认识的开关（实测日志里是
            // "未知开关，已忽略"），而智能让过在"手里有能打的牌 / 还有基础行动次数"时**按设计
            // 拒绝替玩家让过** ⇒ 整局会永久停在 PreCombat，探针永远等不到自己的行动阶段
            // （前几轮实测就卡在这里：视角=2 阶段=PreCombat 费用=0，一百多秒一步不动）。
            // 所以探针自己发 `Pass`：只要"不是马上就能派遣暗藏"，就让过推进。
            //
            // 🔴 **必须有优先权**才发：服务端对"没有行动权的人让过"是**硬拒绝**
            // （`❌ [TurnManager] 当前行动权在玩家1，玩家2不能让过`），每 1.2s 一条纯噪音。
            bool hasPriority = tm.PriorityPlayerId == _viewSeat;
            if (!hasPriority) return;

            // 「现在就能派遣暗藏」的四道**权威同判据**门禁（少一道就会被服务端一路拒掉，白跑一轮）：
            //   · 阶段 `IsActionPhase()`：只认 ActionFirst/ActionSecond（实测在 PreCombat 被拒）；
            //   · 可进步骤 `CanEnterBasicActionMask`：自己的步 + 堆叠空 + 持行动权；
            //   · 次数：本步骤还剩「派遣暗藏」1 次；
            //   · 费用：基础 1 点（额外加价由服务端算，这里取下限）。
            bool canDeployNow = isAction && canEnter && hasCharge && cpm != null && mana >= 1;
            // 已经派遣过一次（阶段 3）⇒ 之后只负责让过推进：否则行动权永远卡在它手上，
            // 对手（另一侧探针/被观察的那一侧）永远轮不到，整局在 ActionFirst 定格。
            if (_covertProbeStage >= 3) canDeployNow = false;
            if (!canDeployNow)
            {
                // 【②-b 先攒费用】本作**没有费用池**：可用费用 = 资产区里未横置的卡数（`GetAvailableMana`）。
                // 探针一路让过 ⇒ 一张资产都没有 ⇒ 费用恒为 0，派遣暗藏永远被"费用不足（需 1）"拒掉
                // （实测门禁日志：行动阶段=1 可进步骤=1 费用=0，卡了整整两轮）。
                // 建立资产是**免费的基础行动**，进场即未横置 ⇒ 立刻提供 1 点费用，同一行动步骤里
                // 就能接着派遣暗藏 —— 真人在这套规则里也是这么打的。
                if (isAction && canEnter && mana < 1 && _covertProbeStage < 3
                    && (cpm == null || cpm.HasEstablishAssetChargeProjected(_viewSeat)))
                {
                    string assetUid = PickEstablishAssetCandidateForProbe();
                    if (!string.IsNullOrEmpty(assetUid) && nowMs - _covertProbePassMs >= 1200)
                    {
                        _covertProbePassMs = nowMs;
                        bool okAsset = SendIntentWithSeat(_viewSeat, PlayerIntent.Kind.EstablishAsset, assetUid);
                        GD.Print("[COVERT-PROBE] 先建立一张资产攒费用（免费基础行动）→ "
                               + (okAsset ? "已上行" : "无可用会话"));
                        return;
                    }
                }

                if (nowMs - _covertProbePassMs >= 1200)
                {
                    _covertProbePassMs = nowMs;
                    bool ok = SendIntentWithSeat(_viewSeat, PlayerIntent.Kind.Pass);
                    GD.Print("[COVERT-PROBE] 让过推进（阶段=" + phase + "）→ "
                           + (ok ? "已上行" : "无可用会话"));
                }
                return;
            }

            bool blocked = cpm.IsDeployCovertBlockedProjected(_viewSeat);

            if (_covertProbeStage == 0)
            {
                ToggleMask(MaskMode.DeployCovert);
                if (_maskMode != MaskMode.DeployCovert) return;
                _covertProbeStage = 1;
                _covertProbeTraceUntilMs = nowMs + 8000;   // 【临时诊断】蒙版期间的逐 tick 跟踪
                GD.Print("[COVERT-PROBE] 已进入「派遣暗藏」蒙版（等价于点按钮）");
                return;
            }

            if (_covertProbeStage != 1) return;
            if (_localHand == null || !GodotObject.IsInstanceValid(_localHand)) return;

            CardUI pick = null;
            foreach (var child in _localHand.GetChildren())
            {
                if (child is not CardUI ui || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (ui.Instance.IsHidden || !ui.CanDrag) continue;
                if (!DeployCovertEligibility.IsEligible(ui.Instance, blocked)) continue;
                pick = ui;
                break;
            }
            if (pick == null) return;

            var slot = _areaSlots[0];
            if (slot == null || !GodotObject.IsInstanceValid(slot)) return;

            // 🔴 落点必须取**己方半边**的中心，不能取槽位中心：槽中心正好压在两个半边的分界线上，
            // `FindOwnAreaUidAt` 用的是 `AreaHalf(slot, _viewSeat).HasPoint()` ⇒ 判成"非法落点"，
            // 实测表现为「蒙版退出 ← 派遣暗藏落点非法」，一次真正的上行都不会发出去（白跑一轮）。
            var half = AreaHalf(slot, _viewSeat);
            if (half == null || !GodotObject.IsInstanceValid(half)) return;

            Vector2 center = half.GetGlobalRect().GetCenter();
            GD.Print($"[COVERT-PROBE] 以争夺区 {slot.AreaUID} 己方半边中心为落点，调用真实拖拽收尾");
            _covertProbeStage = 2;
            OnLocalHandCardDragEnded(pick, center);
            _covertProbeStage = 3;
            // 上行之后的 15 秒才是关键窗口：快照应用 / 原地翻面 / 争夺区重建都发生在这里。
            _covertProbeTraceUntilMs = Time.GetTicksMsec() + 15000;
            GD.Print("[COVERT-PROBE] 拖拽收尾已返回（此后若画面冻住，即由这一步引起）");
        }

        /// <summary>
        /// 【临时诊断】挑一张能用来「建立资产」的手牌：可见、可拖、且没有声明【非资产】。
        /// 判据与权威 `TurnManager.EstablishAsset` / `AutoPassRule.HasBasicActionContent` 同源。
        /// </summary>
        private string PickEstablishAssetCandidateForProbe()
        {
            if (_localHand == null || !GodotObject.IsInstanceValid(_localHand)) return null;
            foreach (var child in _localHand.GetChildren())
            {
                if (child is not CardUI ui || !GodotObject.IsInstanceValid(ui) || ui.Instance == null) continue;
                if (ui.Instance.IsHidden || !ui.CanDrag) continue;
                if (ui.Instance.HasActiveKeyword("非资产")) continue;
                return ui.Instance.UID;
            }
            return null;
        }

        // ==================== 【诊断·2026-11-12】`--wp-badgehover` ====================
        // 用户报障：「Web 版在有结附于秘社的附属上放了指示物后，查看秘社 hover 区域立刻卡死」。
        // 拖拽 + 精确悬停在无头浏览器里做不出来，桌面同局又只报引擎 ERROR、不 abort ⇒
        // 让客户端自己按**生产入口**走一遍，靠浏览器控制台「最后一条打印」定位 wasm 中止点。
        //
        // 状态不是客户端伪造的：走 PM 命令 `setupcouncil`（服务端权威摆盘）→ 下发的快照里
        // 真带 `Counters`，与真人那一局同源。默认关闭，正常游玩零开销。
        //
        // 每一步之间留 1.5s，且每步前后都打日志 —— wasm abort 没有托管异常/栈，
        // 唯一线索就是"最后一条打印"，密集打点才切得开。

        /// <summary>0=等战场就绪；1=已发摆盘命令；2=等快照带计数；3=秘社整卡浮层；4=附属区展开；5=几何轮询；6=成员浮层；7=真实 MouseEntered；8=完成（只打心跳）。</summary>
        private int _councilHoverStage;
        private ulong _councilHoverMs;
        private ulong _councilHoverHeartbeatMs;

        private void TickCouncilHoverProbe()
        {
            if (!global::WebPerfParams.BadgeHoverProbe) return;

            ulong now = Time.GetTicksMsec();
            if (_councilHoverStage >= 8)
            {
                // 还在跑 = 没 abort。每 3 秒一条心跳，用来区分"真的活着"与"日志停在某一帧"。
                if (now - _councilHoverHeartbeatMs >= 3000)
                {
                    _councilHoverHeartbeatMs = now;
                    GD.Print("[BADGEHOVER-PROBE] 心跳：全套悬浮路径已走完，进程仍存活");
                }
                return;
            }
            if (now - _councilHoverMs < 1500) return;
            _councilHoverMs = now;

            // —— 0：等秘社 UI 与客户端投影就绪 ——
            if (_councilHoverStage == 0)
            {
                if (_matchClient == null || _councilCardUIMap.Count == 0)
                {
                    GD.Print("[BADGEHOVER-PROBE] 等待战场（秘社 UI 尚未建出）");
                    return;
                }
                GD.Print("[BADGEHOVER-PROBE] 战场就绪，秘社 UI 数=" + Script.IO.WebSafeText.Int(_councilCardUIMap.Count));
                // 真人那一局是开着 GM 命令框在摆盘的（7:22 日志有 `[PMCommand] ... tap`），
                // 命令框一开 `CardTextVisibility.ShowHintText` 就为 true ⇒ 整卡浮层会走
                // `BuildTestInfo` + `MeasureHintHeight(Font.GetMultilineStringSize)`。
                // 这条分支在默认冒烟里永远不跑，必须显式打开才谈得上"同源复现"。
                CardTextVisibility.Set(true);
                GD.Print("[BADGEHOVER-PROBE] 已打开 GM 提示文本（与真人摆盘时一致）");
                _councilHoverStage = 1;
                return;
            }

            // —— 1：服务端摆盘（双方各摆一份，保证任意视角都能看到）——
            if (_councilHoverStage == 1)
            {
                GD.Print("[BADGEHOVER-PROBE] 发送 setupcouncil（结附于秘社 + 冥想标志）");
                SendPMBatch("setupcouncil 1\nsetupcouncil 2");
                _councilHoverStage = 2;
                return;
            }

            // —— 2：等快照里真的出现"带计数的附属" ——
            CouncilCardUI target = null;
            CardInstance counterInst = null;
            foreach (var kv in _councilCardUIMap)
            {
                var host = kv.Value;
                if (host == null || !GodotObject.IsInstanceValid(host)) continue;
                var ci = host.Instance;
                if (ci?.AttachedCards == null) continue;
                foreach (var m in ci.AttachedCards)
                {
                    if (m == null || !ReferenceEquals(m.AttachedTo, ci)) continue;
                    if (m.Counters == null || m.Counters.Count == 0) continue;
                    target = host; counterInst = m; break;
                }
                if (target != null) break;
            }
            if (_councilHoverStage == 2)
            {
                if (target == null)
                {
                    GD.Print("[BADGEHOVER-PROBE] 等待快照（附属/指示物尚未下发）");
                    return;
                }
                GD.Print("[BADGEHOVER-PROBE] 快照已到：秘社=" + target.Instance?.UID
                         + " 附属=" + counterInst.UID + " 指示物种类=" + Script.IO.WebSafeText.Int(counterInst.Counters.Count));
                _councilHoverStage = 3;
                return;
            }

            // —— 3：悬浮秘社卡本体（整卡浮层，生产入口 CardPreviewBus.RequestHover）——
            if (_councilHoverStage == 3)
            {
                GD.Print("[BADGEHOVER-PROBE] Step3 前：RequestHover(秘社)");
                CardPreviewBus.RequestHover(target);
                GD.Print("[BADGEHOVER-PROBE] Step3 后：秘社整卡浮层已返回");
                _councilHoverStage = 4;
                return;
            }

            // —— 4：悬浮"附属区×N"胶囊（展开面板，生产入口 ShowBadgePeek）——
            if (_councilHoverStage == 4)
            {
                GD.Print("[BADGEHOVER-PROBE] Step4 前：ShowBadgePeek(附属)");
                ShowBadgePeek(target, CardBadgeKind.Attach);
                // 树序是本轮的核心观测点：钉失败 ⇒ 面板留在树序末尾，GUI 命中先吃它 ⇒ 界面像卡死。
                int peekIdx = _badgePeek != null && GodotObject.IsInstanceValid(_badgePeek) ? _badgePeek.GetIndex() : -1;
                int padIdx = _pmPad != null && GodotObject.IsInstanceValid(_pmPad) ? _pmPad.GetIndex() : -1;
                GD.Print("[BADGEHOVER-PROBE] Step4 树序：peek=" + Script.IO.WebSafeText.Int(peekIdx)
                         + " pmPad=" + Script.IO.WebSafeText.Int(padIdx)
                         + " 正确=" + (peekIdx >= 0 && padIdx >= 0 && peekIdx < padIdx ? "是" : "否"));
                GD.Print("[BADGEHOVER-PROBE] Step4 后：展开面板已返回");
                _councilHoverStage = 5;
                return;
            }

            // —— 5：几何轮询路径（TickHover 命中胶囊 → 再走一次 ShowBadgePeek）——
            if (_councilHoverStage == 5)
            {
                var rel = target.GetNodeOrNull<Control>("__CardRelations/Attach");
                if (rel == null || !GodotObject.IsInstanceValid(rel))
                {
                    GD.Print("[BADGEHOVER-PROBE] Step5 跳过：附属胶囊节点不存在");
                    _councilHoverStage = 6;
                    return;
                }
                Vector2 at = CardLayoutHelper.VisualGlobalRect(rel).GetCenter();
                GD.Print("[BADGEHOVER-PROBE] Step5 前：CardBadges.TickHover(胶囊中心)");
                CardBadges.TickHover(at);
                GD.Print("[BADGEHOVER-PROBE] Step5 后：几何轮询已返回");
                _councilHoverStage = 6;
                return;
            }

            // —— 6：展开面板里的成员整卡浮层（那张带指示物的附属卡的完整卡面）——
            if (_councilHoverStage == 6)
            {
                GD.Print("[BADGEHOVER-PROBE] Step6 前：成员整卡浮层（重复 3 次，绕开 Web 卡图首悬停未缓存）");
                for (int i = 0; i < 3; i++)
                {
                    CardUI mirror = FindFirstChildCardUI(_badgePeek);
                    if (mirror != null && GodotObject.IsInstanceValid(mirror) && mirror.Instance != null)
                        CardPreviewBus.RequestHover(mirror);
                    else break;
                }
                CardUI m2 = FindFirstChildCardUI(_badgePeek);
                GD.Print("[BADGEHOVER-PROBE] Step6 后：成员浮层已返回 UID="
                         + (m2?.Instance?.UID ?? "-") + " 浮层可见="
                         + (CardPreviewBus.Overlay?.IsShowing == true ? "是" : "否"));
                _councilHoverStage = 7;
                return;
            }

            // —— 7：真实 MouseEntered 处理器（放大动画 + TrackAnchor 逐帧跟随），补齐上一步直接调
            //     RequestHover 时绕开的 `CouncilCardUI.OnMouseEnteredPreview` / `UpdateHoverVisual` ——
            if (_councilHoverStage == 7)
            {
                GD.Print("[BADGEHOVER-PROBE] Step7 前：EmitSignal(MouseEntered) 秘社卡");
                target.EmitSignal(Control.SignalName.MouseEntered);
                CardUI mirror7 = FindFirstChildCardUI(_badgePeek);
                if (mirror7 != null && GodotObject.IsInstanceValid(mirror7))
                    mirror7.EmitSignal(Control.SignalName.MouseEntered);
                GD.Print("[BADGEHOVER-PROBE] Step7 后：真实 hover 处理器已返回，后续逐帧动画开始跑");
                _councilHoverStage = 8;
            }
        }

        /// <summary>【诊断】递归找出节点下第一个 `CardUI`（展开面板里的镜像卡）。</summary>
        private static CardUI FindFirstChildCardUI(Node root)
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) return null;
            foreach (Node child in root.GetChildren())
            {
                if (child is CardUI ui) return ui;
                CardUI found = FindFirstChildCardUI(child);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>按当前蒙版统一刷新"派遣暗藏/建立资产"两个按钮的高亮（对齐单机 `Arena.Mask.UpdateActionButtons`）。
        /// 联机无 charge 概念，只刷 Modulate：命中当前蒙版＝浅绿 (0.7,1,0.7)，否则复位白色。</summary>
        private void UpdateOnlineActionButtons()
        {
            var active = new Color(0.7f, 1f, 0.7f);
            if (_deployCovertBtn != null && GodotObject.IsInstanceValid(_deployCovertBtn))
                _deployCovertBtn.Modulate = (_maskMode == MaskMode.DeployCovert) ? active : Colors.White;
            if (_establishAssetBtn != null && GodotObject.IsInstanceValid(_establishAssetBtn))
                _establishAssetBtn.Modulate = (_maskMode == MaskMode.EstablishAsset) ? active : Colors.White;
        }

        /// <summary>
        /// 【2026-12-04·用户报障】把"纯鼠标按钮"设成**不可聚焦**（`FocusMode=None`）。
        ///
        /// 为什么：Godot 的 `BaseButton` 一旦持有焦点，就会把 `ui_accept`（默认含 **Space**/Enter）
        /// 当成"按我"并 `accept_event()` 吞掉 ⇒ `_UnhandledKeyInput` 里的 `case Key.Space`（让过）
        /// 永远收不到。而战场上的卡牌 / 争夺区槽位 / 堆叠面板**都不可聚焦**，点它们不会转移焦点
        /// （见 `ArenaInputFocusTests` 的踩坑记录），`ReleaseCommandInputFocusOnClickOutside` 也只管
        /// 命令框和 PM 面板输入框 ⇒ 点过一次「建立资产」后，焦点会一直停在那个按钮上。
        ///
        /// 玩家看到的就是：没行动权时点按钮（门禁拦下、界面没动静，焦点却留下了）→ 等真正轮到自己、
        /// 按空格想让过 → 空格被按钮吃掉、反而又点了一次建立资产 → 门禁这次通过 ⇒ 蒙版和提示窗
        /// 在"获得行动权的那一刻"弹出来，而让过根本没发出去。
        ///
        /// 这些按钮一律靠鼠标点击操作（键盘快捷方式是空格让过 / F1·F2），所以摘掉焦点零损失。
        /// </summary>
        private static void MakeMouseOnly(Control control)
        {
            if (control == null || !GodotObject.IsInstanceValid(control)) return;
            control.FocusMode = Control.FocusModeEnum.None;
        }

        // ============================================================
        // 【2026-11-07·用户口径】蒙版模式的"操作提示窗 + 落点描边"
        // ------------------------------------------------------------
        // 用户原文：
        //   ①「玩家激活建立资产按钮的时候增加提示窗，拖拽绿色高亮进入资产区建立资产。
        //      玩家退出建立资产或者成功建立资产关闭提示（和关高亮逻辑一致）」
        //   ②「玩家激活秘密派遣按钮的时候增加提示窗，拖拽紫色高亮卡进入地区派遣暗藏者，
        //      退出秘密派遣或者派遣完毕关闭提示（和关高亮逻辑一致）」
        // 所以开合**故意只有一条路径**：`SyncMaskGuides` 读 `_maskMode`，由 `ToggleMask` /
        // `ExitOnlineMask` 两处驱动 —— 与手牌灰/绿蒙版（`ApplyOnlineMaskDragGate`）严格同源。
        // 提示窗复用 `TargetSelectionWindow` 场景的"只读提示"形态（同款外观、无按钮、玩家关不掉），
        // 因此**不能**走 `_onlineTargetWindow`：那个实例在取目标流程里随时会被重新 `Open`。
        // ============================================================

        /// <summary>
        /// 争夺区落点描边色。**只有秘密派遣描**（落点唯一＝己方争夺区）；
        /// 建立资产不再给地区描边（用户 2026-11-07 口径："建立资产地区不需要高亮"），
        /// 它只保留"己方资产区绿框"这一个视觉锚点。
        /// </summary>
        private static Color? MaskAreaTint(MaskMode mode)
            => mode == MaskMode.DeployCovert ? MaskPurple : (Color?)null;

        /// <summary>蒙版三层可见性的唯一开关：提示窗 + 争夺区描边 + 己方资产区描边。</summary>
        private void SyncMaskGuides()
        {
            switch (_maskMode)
            {
                case MaskMode.EstablishAsset:
                    ShowMaskHint("建立资产",
                        "拖拽「绿色高亮」手牌到己方资产区（绿框）或任一争夺区，即可建立资产。\n"
                        + "再次点击「建立资产」按钮，或把卡拖回手牌区即取消。");
                    ApplyMaskAreaHighlights(MaskAreaTint(_maskMode));   // null ⇒ 地区不描边
                    SetAssetMaskFrame(true);
                    return;
                case MaskMode.DeployCovert:
                    ShowMaskHint("秘密派遣",
                        "拖拽「紫色高亮」手牌到己方争夺区（紫框），即可作为暗藏者秘密派遣。\n"
                        + "再次点击「派遣暗藏」按钮，或把卡拖回手牌区即取消。");
                    ApplyMaskAreaHighlights(MaskAreaTint(_maskMode));
                    SetAssetMaskFrame(false);
                    return;
                default:
                    HideMaskHint();
                    ApplyMaskAreaHighlights(null);
                    SetAssetMaskFrame(false);
                    return;
            }
        }

        /// <summary>懒加载"只读提示窗"（与取目标窗同一个场景，但是**另一个实例**，互不干扰）。</summary>
        private void EnsureMaskHintWindow()
        {
            if (_maskHintWindow != null && GodotObject.IsInstanceValid(_maskHintWindow)) return;
            if (_targetWindowScene == null)
                _targetWindowScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/TargetSelectionWindow.tscn");
            if (_targetWindowScene == null)
            {
                GD.PrintErr("[ArenaOl] MaskHint: TargetSelectionWindow.tscn 加载失败");
                return;
            }
            _maskHintWindow = _targetWindowScene.Instantiate<TargetSelectionWindow>();
            _maskHintWindow.Name = "MaskHintWindow";
            AddChild(_maskHintWindow);
        }

        private void ShowMaskHint(string title, string hint)
        {
            EnsureMaskHintWindow();
            if (_maskHintWindow == null || !GodotObject.IsInstanceValid(_maskHintWindow)) return;
            _maskHintWindow.ShowNotice(title, hint);
        }

        private void HideMaskHint()
        {
            if (_maskHintWindow == null || !GodotObject.IsInstanceValid(_maskHintWindow)) return;
            _maskHintWindow.HideNotice();
        }

        /// <summary>争夺区落点描边：`null` ＝ 全部关闭（退出蒙版）。</summary>
        private void ApplyMaskAreaHighlights(Color? tint)
        {
            if (_areaSlots == null) return;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                if (tint.HasValue) slot.SetMaskHighlight(true, tint.Value);
                else slot.SetMaskHighlight(false, Colors.White);
            }
        }

        /// <summary>己方资产区的绿色描边框（建立资产专用；不拦截鼠标，纯视觉）。</summary>
        private void SetAssetMaskFrame(bool on)
        {
            // 关闭时只隐藏、不挪容器：切视角会先按旧座位刷一次(true)、再按新座位刷一次(false)，
            // 若 false 也重建，就会在新视角资产区里留一个"永远不可见的 Panel"，来回切视角还会再堆。
            // 旧实例 parent 失效的情况留给下一次 on=true 的重建分支回收。
            if (!on && _assetMaskFrame != null && GodotObject.IsInstanceValid(_assetMaskFrame))
            {
                _assetMaskFrame.Visible = false;
                return;
            }

            var asset = AssetCtr(_viewSeat);
            if (asset == null || !GodotObject.IsInstanceValid(asset)) return;

            if (_assetMaskFrame == null || !GodotObject.IsInstanceValid(_assetMaskFrame)
                || _assetMaskFrame.GetParent() != asset)
            {
                if (_assetMaskFrame != null && GodotObject.IsInstanceValid(_assetMaskFrame))
                    _assetMaskFrame.QueueFree();
                var sb = new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0f), BorderColor = MaskGreen };
                sb.SetBorderWidthAll(0);
                _assetMaskFrame = new Panel
                {
                    Name = "AssetMaskFrame",
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    Visible = false,
                };
                _assetMaskFrame.AddThemeStyleboxOverride("panel", sb);
                _assetMaskFrame.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                _assetMaskFrame.ZIndex = 200;   // 压在资产卡之上（否则被卡面盖住等于没画）
                asset.AddChild(_assetMaskFrame);
                CardGlow assetGlow = null;
                CardGlow.Apply(_assetMaskFrame,ref assetGlow,Rim.Asset);
            }
            _assetMaskFrame.Visible = on;
        }

        /// <summary>
        /// 退出蒙版（回到普通可出牌状态）并刷新手牌蒙版与可拖起资格（对齐单机 ExitMask → RefreshMaskUI）。
        /// `reason` 非空时打一条日志 —— 自动退出（守卫）与玩家主动取消必须能从日志区分开。
        /// **幂等**：已经是 `None` 时直接返回，重复调用（回执兜底、守卫、主动取消撞在一起）不会重复刷视觉。
        /// </summary>
        private void ExitOnlineMask(string reason = null)
        {
            if (_maskMode == MaskMode.None) return;
            var prev = _maskMode;
            _maskMode = MaskMode.None;
            ClearMaskStamp();            // 【2026-12-04】步骤签名随蒙版一起作废（下一次装填重记）
            ApplyOnlineMaskDragGate();   // 清除手牌灰/绿蒙版 + 恢复普通可拖起
            UpdateOnlineActionButtons(); // 按钮高亮复位（落点取消/意图上行后同样要复位，避免残留）
            SyncMaskGuides();            // 【2026-11-07】提示窗/落点描边同一条路径关闭（与手牌蒙版一致）
            if (!string.IsNullOrEmpty(reason))
                GD.Print($"[ArenaOl] 蒙版退出 P{_viewSeat}:{prev} ← {reason}");
        }

        /// <summary>
        /// 退掉**指定座位**那一份蒙版（热座下回执兜底要用：上行是替 `_actingSeat` 发的，
        /// 而 `_maskMode` 读写的是当前视角座位）。非当前视角的那一份只改状态、不刷视觉 ——
        /// 切过去时 `ResetViewStateForSeatSwitch` 会按状态重建。
        /// </summary>
        private void ExitOnlineMaskForSeat(int seat, string reason = null)
        {
            if (seat == _viewSeat) { ExitOnlineMask(reason); return; }
            if (MaskOf(seat) == MaskMode.None) return;
            var prev = MaskOf(seat);
            _maskBySeat[seat == 2 ? 1 : 0] = MaskMode.None;
            _maskStampValid[seat == 2 ? 1 : 0] = false;   // 签名跟蒙版同一格，一起作废
            if (!string.IsNullOrEmpty(reason))
                GD.Print($"[ArenaOl] 蒙版退出 P{seat}:{prev} ← {reason}");
        }

        /// <summary>
        /// 本地玩家手牌拖拽结束：**严格对齐单机 `CardDragController.OnCardDragEnded` 的落点语义**：
        ///  ① 拖回自己手牌区 → 取消（不发意图，卡自行归位）；
        ///  ② 蒙版模式（派遣暗藏/建立资产）→ 专属分支；
        ///  ③ 目标卡：**仅当为合法打出目标**才取（秘社同理）——判据见 `IsLegalPlayTargetForClient`
        ///     （服务端投影优先 + 同一规则函数兜底）；
        ///  ④ 地区落点：角色可落在己方争夺区或地区卡面上；其它卡仅在允许地区目标时取地区。
        ///  ⑤ 角色卡未命中上述区域 → 不发意图。
        ///  ⑥ 事务卡需目标且两者皆空 → 弹出选目标（对齐单机 `BeginSorceryTargetSelection`）；
        ///  ⑦ 其它需目标卡两者皆空 → 不发意图（等价单机退回手牌）。
        /// </summary>
        private void OnLocalHandCardDragEnded(CardUI cardUI, Vector2 dropPos)
            => ResolveHandPlay(cardUI, dropPos, pickTargets: false);

        // 两条输入路径共用蒙版、出牌门禁、选项分流和提交。只有拖拽按坐标推断目标及手牌行动。
        private void ResolveHandPlay(CardUI cardUI, Vector2 dropPos, bool pickTargets, string selectedArea = null)
        {
            WebDiagnostics.Mark("hand.drop", $"card={cardUI?.Instance?.PlayerTemplate?.UID} busy={_activationSelectionBusy} notice={_noticeWindowOpen}");
            if (_handTargetArrow != null) _handTargetArrow.Visible = false;
            HealStaleLocalModalFlag();
            if (_activationSelectionBusy || _noticeWindowOpen) { GD.Print($"[ArenaOl] ⏸ 交互被本地模态吞掉（busy={_activationSelectionBusy} notice={_noticeWindowOpen}）→ 已提示并自愈检查"); return; }   // 本地模态：效果选择/选目标/提示窗/对抗窗口期间禁止拖拽出牌
            if (cardUI?.Instance == null) return;
            if (_matchClient == null || !IsLocalPlayer(_localHandOwner)) return;   // 输入隔离：只操作本地玩家
            var inst = cardUI.Instance;
            var tmpl = inst.PlayerTemplate;
            if (tmpl == null) return;
            var cardUid = inst.UID;

            // ① 拖回自己手牌区 = 取消打出（对齐单机）
            // 【2026-11-07·用户口径】蒙版下拖回手牌**必须同时退出蒙版**：提示窗文案早就写着
            // "或把卡拖回手牌区即取消"，但这里原来只 `return` ⇒ 卡回手了、提示窗和绿/紫高亮还亮着。
            if (!pickTargets && ((_localHand != null && _localHand.GetGlobalRect().HasPoint(dropPos))
                || cardUI.GetVisualGlobalRect().HasPoint(dropPos)))
            {
                GD.Print($"[ArenaOl] 拖回手牌区，取消出牌：{tmpl.CardName}");
                ExitOnlineMask("拖回手牌区取消");
                return;
            }

            // ② 蒙版模式（与单机 HandleMaskDrop 同义）
            if (_maskMode == MaskMode.DeployCovert)
            {
                if (pickTargets && selectedArea == null) { ChooseHandArea(cardUI); return; }
                var areaUid = selectedArea ?? FindOwnAreaUidAt(dropPos);
                if (string.IsNullOrEmpty(areaUid))
                {
                    GD.Print("[ArenaOl] 派遣暗藏需拖到己方争夺区（服务端将拒绝非法落点）");
                    ExitOnlineMask("派遣暗藏落点非法");
                    return;
                }
                // 【2026-11-07·用户口径】退出**不等回执**：上行后立刻收干净。
                // 回执（若有）只用于"再兜一次"，见 `OnClientIntentRejected` 里的 intentId 比对。
                _maskUplinkIntentId = SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.DeployCovert, cardUid, areaUid);
                _maskUplinkSeat = _actingSeat;
                ExitOnlineMask("派遣暗藏已上行");
                GD.Print($"[ArenaOl] 上行 DeployCovert: {inst.PlayerTemplate?.CardName} → 地区 {areaUid}");
                return;
            }

            if (_maskMode == MaskMode.EstablishAsset)
            {
                // 对齐单机 HandleMaskDrop：建立资产需落到「己方资产区」或「任一争夺区」，否则取消（不发意图）
                var ownAsset = AssetCtr(_viewSeat);   // 【P1】视角归一
                if (pickTargets && GodotObject.IsInstanceValid(ownAsset))
                    dropPos = ownAsset.GetGlobalRect().GetCenter();
                bool droppedOnAsset = ownAsset != null && GodotObject.IsInstanceValid(ownAsset)
                                      && ownAsset.GetGlobalRect().HasPoint(dropPos);
                bool droppedOnArea = !pickTargets && !string.IsNullOrEmpty(FindTargetAreaUidAt(dropPos));
                if (!droppedOnAsset && !droppedOnArea)
                {
                    GD.Print("[ArenaOl] 建立资产：需拖到己方资产区或争夺区，本次不发意图");
                    ExitOnlineMask("建立资产落点非法");
                    return;
                }
                _maskUplinkIntentId = SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.EstablishAsset, cardUid);
                _maskUplinkSeat = _actingSeat;
                ExitOnlineMask("建立资产已上行");
                GD.Print($"[ArenaOl] 上行 EstablishAsset: {inst.PlayerTemplate?.CardName}");
                return;
            }

            var clientCardMgr = _matchClient.ClientCardManager;
            bool isCharacter = (tmpl.CategoryFlag & CardCategory.Character) != 0;
            bool requiresTarget = tmpl.GetRequiresTarget();

            // 【2026-10 用户口径·JC110】手牌中的"**手牌行动**"卡（`Scope = ZoneScope.HandZone` 的激活能力，
            // 如 JC110 闲人的绿地）**拖到合法目标上＝发动该能力**（上行 ActivateAbility，服务端权威付费/入堆叠），
            // 与"双击 → 取目标"同一出口（`SendActivation`）。对齐单机 `CardDragController.TryHandActivateDrop`。
            // **只在真的发动了**才提前返回 —— 手牌行动卡往往**同时是可正常打出的牌**（JC110 自身是 3 费角色卡），
            // 拖到己方争夺区的普通打出必须继续走下面的 `PlayCard` 流程（用户实测·JC110①："依然无法付费正面打出"）。
            if (!pickTargets)
            {
                var handAbility = ActivateEligibility.GetHandScopedActivateAbility(inst);
                if (handAbility != null)
                {
                    var dropHit = PickFieldCardAt(dropPos);
                    bool canActOnDrop = dropHit?.Instance != null
                        && ComputeLegalCardTargetUids(inst, handAbility).Contains(dropHit.Instance.UID);
                    if (canActOnDrop)
                    {
                        GD.Print($"[ArenaOl] 手牌行动拖拽发动：{tmpl.CardName} → 目标 {dropHit.Instance.PlayerTemplate?.CardName}" +
                                 $"（{handAbility.EffectId}，上行 ActivateAbility 由服务端裁决）");
                        ClearHandDragTargetHighlights();
                        ChooseActivationAbility(inst, handAbility);
                        return;
                    }
                    GD.Print($"[ArenaOl] 手牌行动落点不是激活目标（落点={dropHit?.Instance?.PlayerTemplate?.CardName ?? "空"}）" +
                             "→ 交回普通打出流程");
                }
            }

            // 【2026-11-22·用户报障】**出牌第一步即判门禁**：没有行动权 / 不在自己的行动步骤 / 基础行动窗口
            // 未关闭时，当场提示并不再往下走"选目标 / 选分支 / 额外费用"——否则玩家先选完才被告知不能打。
            if (!PassLocalPlayGate(inst, out string playGateReason))
            {
                GD.Print($"[ArenaOl] 出牌前置门禁拒绝：{tmpl.CardName} → {playGateReason}");
                ShowNoticeWindow($"不能打出「{tmpl.CardName}」：{playGateReason}");
                return;
            }

            // 同时允许地区和卡牌目标时，拖拽只发起选择，多槽与模式由服务端收集。
            if (HasCardAndAreaPlayTargets(tmpl) || (pickTargets && !isCharacter &&
                (requiresTarget || tmpl.GetAllowedTargets().Contains(TargetKind.Area))))
            {
                if (tmpl.PlayChoice || IsMultiTargetCard(inst)
                    || MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast) != null)
                    SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.PlayCard, cardUid, "", "");
                else
                    BeginOnlinePlayCardTargetSelection(inst);
                return;
            }

            // ③ 目标卡：仅"合法打出目标"才算命中（对齐单机 IsLegalCardTarget；避免把非法落点直接发给服务端）
            // 【P2】合法性判据优先取服务端投影（IsLegalPlayTargetForClient 内部：投影优先 + 同一规则函数兜底）
            if (pickTargets && isCharacter && selectedArea == null)
            {
                ChooseHandArea(cardUI);
                return;
            }
            string targetCardUid = "";
            var hitUi = pickTargets ? null : PickFieldCardAt(dropPos);   // 仅争夺区/附属区（不含手牌，对齐单机 PickAreaCardAt）
            if (hitUi?.Instance != null && clientCardMgr != null && IsLegalPlayTargetForClient(inst, hitUi.Instance))
                targetCardUid = hitUi.Instance.UID;
            // 秘社（CouncilCardUI 不在 _cardUIMap）：命中本方秘社区且为合法目标时才取（对齐单机）
            if (!pickTargets && string.IsNullOrEmpty(targetCardUid) && clientCardMgr != null)
            {
                var councilContainer = CouncilCtr(_viewSeat);   // 【P1】视角归一
                if (councilContainer != null && GodotObject.IsInstanceValid(councilContainer)
                    && councilContainer.GetGlobalRect().HasPoint(dropPos))
                {
                    var councilCards = _matchClient.ClientZoneManager?.GetZoneCards(CardZone.CouncilZone, _viewSeat);
                    var councilInst = councilCards?.Find(c => c != null);
                    if (councilInst != null && IsLegalPlayTargetForClient(inst, councilInst))
                        targetCardUid = councilInst.UID;
                }
            }

            // ④ 角色可落到己方半区或地区卡面，其余卡按地区目标资格处理。
            string targetAreaUid = "";
            if (string.IsNullOrEmpty(targetCardUid))
            {
                if (isCharacter) targetAreaUid = selectedArea ?? FindOwnAreaUidAt(dropPos, includeAreaCard: true);
                else if (tmpl.GetAllowedTargets().Contains(TargetKind.Area)) targetAreaUid = FindTargetAreaUidAt(dropPos);
            }

            // 可选地区结附：落到不满足条件的地区等于不选择该可选目标，仍正常打出。
            // 仅清除可选段的地区；必选地区卡继续由既有候选/服务端复检拒绝。
            var optionalAreaEffect = tmpl.EffectDataList?.FirstOrDefault(e =>
                e.Timing == Script.Data.Effects.EffectTiming.OnSorceryCast && e.OptionalPlayAreaTarget);
            if (!string.IsNullOrEmpty(targetAreaUid) && optionalAreaEffect != null
                && !string.IsNullOrEmpty(optionalAreaEffect.PlayAreaSubCategory)
                // 【TK002·2026-11-28】同 9293：判据统一走 `AreaHasSubCategory`（实例授予 ∪ 模板），
                // 否则被「黄昏界域」授予黄昏的地区会被当成"不满足可选条件"而静默丢弃。
                && !(_matchClient.ClientAreaManager?.AreaHasSubCategory(targetAreaUid, optionalAreaEffect.PlayAreaSubCategory) ?? false))
                targetAreaUid = "";

            // ⑤ 角色卡必须指向可落位的地区。
            if (isCharacter && string.IsNullOrEmpty(targetAreaUid))
            {
                GD.Print($"[ArenaOl] 角色卡需指向己方争夺区或地区卡面，本次不发意图：{tmpl.CardName}");
                return;
            }

            // ⑥ 事务卡（需目标）：拖出后弹窗选目标（对齐单机 BeginSorceryTargetSelection）
            // 【JC082·用户口径】声明了 `PlayChoice`（打出时"选择一项"）的**附属卡**同样"拖出即上行裸意图"，
            // 由服务端按 `SelectEffectMode` → 该模式目标 的顺序驱动（对齐 JC063 的两个窗）。
            if (tmpl.PlayChoice && string.IsNullOrEmpty(targetCardUid) && string.IsNullOrEmpty(targetAreaUid))
            {
                SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.PlayCard, cardUid, "", "");
                GD.Print($"[ArenaOl] 【JC082 选择一项】上行 PlayCard（无目标，由服务端驱动选择一项再取该项目的目标）: {tmpl.CardName}");
                return;
            }
            if (IsSorceryRequiringTarget(inst)
                && string.IsNullOrEmpty(targetCardUid) && string.IsNullOrEmpty(targetAreaUid))
            {
                // 【2026-09 修复·用户实测 JC063（联机，用户报 3 个窗）】**声明了"选择一项"模式的事务卡必须
                // 先选模式、再按所选模式取目标**——不能先弹"通用选目标"框。原实现先走
                // `BeginOnlinePlayCardTargetSelection`（通用选目标框），玩家点完目标上行 `PlayCard` 后
                // 服务端才发现"需要先选择一项模式"→ 又下发模式请求 → 再下发该模式的目标请求，
                // 于是"通用框 → 模式框 → 目标框"三个窗（用户口径："第一个选择目标框是通用框，在这个效果里不需要"）。
                // 修法＝与单机 `CardDragController.DragEnd` 的 A110② 同款：模式卡直接上行"裸打出意图"，
                // 由服务端按 `SelectEffectMode` → 该模式目标 的正确顺序驱动（**最多 2 个窗**）。
                var modeEffect = Script.Manager.MultiTargetSlots.FindModeEffect(
                    tmpl, Script.Data.Effects.EffectTiming.OnSorceryCast)
                ?? Script.Manager.MultiTargetSlots.PlayChoiceEffect(tmpl);   // 【JC082】打出时"选择一项"
                if (modeEffect != null)
                {
                    SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.PlayCard, cardUid, "", "");
                    GD.Print($"[ArenaOl] 【K16 模式分支】上行 PlayCard（无目标，由服务端先驱动『选择一项』再取该模式目标）: {tmpl.CardName}");
                    return;
                }
                // 【K15·多目标】声明了 TargetSlots 的卡：客户端**不本地取目标**，只发"裸打出意图"，
                // 由服务端一次性聚合下发"一个窗多选"请求（JC062/JC021 ⇒ `Kind.FieldMultiPick`；
                // JC092/JC133 等区域牌堆形状 ⇒ 仍逐槽 + 确认面板）。用户 2026-09 口径。
                if (IsMultiTargetCard(inst))
                {
                    SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.PlayCard, cardUid, "", "");
                    GD.Print($"[ArenaOl] 【K15 多目标】上行 PlayCard（无目标，由服务端驱动取目标）: {tmpl.CardName}");
                    return;
                }
                BeginOnlinePlayCardTargetSelection(inst);
                return;
            }

            // ⑦ 其它需目标卡未命中合法目标 → 不发意图（等价单机退回手牌）
            if (requiresTarget && string.IsNullOrEmpty(targetCardUid) && string.IsNullOrEmpty(targetAreaUid))
            {
                GD.Print($"[ArenaOl] {tmpl.CardName} 需要目标但未命中合法目标，本次不发意图");
                return;
            }

            SendPlayIntent(cardUI, dropPos, PlayerIntent.Kind.PlayCard, cardUid,
                targetAreaUid ?? "", targetCardUid ?? "");
            GD.Print($"[ArenaOl] 上行 PlayCard: {tmpl.CardName} targetArea={targetAreaUid ?? "无"} targetCard={targetCardUid ?? "无"}");
        }

        /// <summary>查找落点命中的地区槽位（任一侧争夺区容器内即算命中，用于结附地区类卡）。</summary>
        private string FindTargetAreaUidAt(Vector2 globalPos)
        {
            if (!AreaViewportContains(globalPos)) return null;
            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                // 【2026-11-01 修复·"拖拽到地区无反馈"】原判定只查 `Player1Area`/`Player2Area` 两个半区，
                // 而**地区卡面画在槽位中间的 `CardContainer`**（不在任一半区内）⇒ 拖到地区牌上判定落空、不发意图。
                // 兜底＝槽位自身矩形（目标就是"这个地区"，落在槽内任意位置都算）。
                bool hit = (slot.Player1Area != null && slot.Player1Area.GetGlobalRect().HasPoint(globalPos))
                           || (slot.Player2Area != null && slot.Player2Area.GetGlobalRect().HasPoint(globalPos))
                           || slot.GetGlobalRect().HasPoint(globalPos);
                if (hit) return slot.AreaUID;
            }
            return null;
        }

        /// <summary>是否为"需要目标的事务卡"（与单机 CardDragController 的判定一致：Sorcery 类别 + GetRequiresTarget）。</summary>
        private static bool IsSorceryRequiringTarget(CardInstance inst)
        {
            if (inst?.PlayerTemplate is not PlayerCardData tmpl) return false;
            if ((tmpl.CategoryFlag & CardCategory.Sorcery) == 0) return false;
            return tmpl.GetRequiresTarget();
        }

        /// <summary>【K15】该卡是否声明了多目标槽位（由服务端驱动逐槽选择 + 确认面板）。</summary>
        private static bool IsMultiTargetCard(CardInstance inst)
            => inst?.PlayerTemplate is PlayerCardData tmpl
            && Script.Manager.MultiTargetSlots.FindMultiTargetEffect(tmpl, Script.Data.Effects.EffectTiming.OnSorceryCast) != null;

        /// <summary>按卡模板 UID 推断卡图目录（与 CardUI/StackEntryUI 的规则一致）。</summary>
        private static string ResolvePlayerCardImagePath(string uid) => CardArtPath.ForPlayer(uid);

        /// <summary>
        /// 【2026-10-20】秘社卡卡图路径**回退**（只有 UID、没有模板对象的场合）。
        /// 目录不能按 UID 前缀推（`MSJC` ≠ `JC`），统一走 `CardArtPath` 的约定。
        /// </summary>
        private static string ResolveCouncilCardImagePath(string uid) => CardArtPath.ForCouncil(null, uid);

        /// <summary>从己方半区取地区。正常打出角色时也接受实际可见的地区卡面。</summary>
        private string FindOwnAreaUidAt(Vector2 globalPos, bool includeAreaCard = false)
        {
            if (!AreaViewportContains(globalPos)) return null;
            if (includeAreaCard)
                for (int i = _areaSlots.Count - 1; i >= 0; i--)
                {
                    var slot = _areaSlots[i];
                    if (!GodotObject.IsInstanceValid(slot)) continue;
                    var card = slot.GetAreaCardUI();
                    if (GodotObject.IsInstanceValid(card) && card.IsVisibleInTree()
                        && card.GetVisualGlobalRect().HasPoint(globalPos))
                        return slot.AreaUID;
                }

            foreach (var slot in _areaSlots)
            {
                if (slot == null || !GodotObject.IsInstanceValid(slot)) continue;
                var ownArea = AreaHalf(slot, _viewSeat);   // 【P1】视角归一
                if (ownArea != null && ownArea.GetGlobalRect().HasPoint(globalPos))
                    return slot.AreaUID;
            }
            return null;
        }
    }
}
