using System;
using Godot;
using Script.IO;
using Script.Manager;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    // Cooperative boundary only. Never interrupt a rule, a pair of seat deliveries or a choice.
    internal sealed class MatchFrameBudget
    {
        internal const ulong SliceUsec = 5000;
        // Leave room for both seat projections before starting a trailing publication.
        internal static bool YieldBeforeProjection(ulong ruleUsec) => ruleUsec >= SliceUsec / 2;

        internal bool YieldAfterProjection(ulong now)
            => Delivering && DeferDelivery(now);
        private double _hostElapsed;
        private bool _deliveryPending, _planned;
        private ulong _start;
        private bool _presentationReserved;

        // 只在已完成投递且本帧工作较重时，给已排队的 UI 留一帧。
        // 不抢占待下发的尾快照，也不能连续占用两帧。
        internal bool ReservePresentation(ulong now)
        {
            if (_deliveryPending || _presentationReserved || now - _start < 8000) return false;
            return _presentationReserved = true;
        }

        internal bool ConsumePresentation(double delta)
        {
            if (!_presentationReserved) return false;
            _presentationReserved = false;
            _hostElapsed += delta;
            return true;
        }

        internal bool Animating;
        internal bool Delivering { get; private set; }
        internal bool Begin(double delta, ulong now, out double hostDelta)
        {
            _start = now;
            _planned = false;
            _hostElapsed += delta;
            hostDelta = 0;
            Delivering = _deliveryPending;
            if (_deliveryPending)
            {
                _deliveryPending = false;
                return false;
            }
            hostDelta = _hostElapsed;
            _hostElapsed = 0;
            return true;
        }

        internal bool DeferDelivery(ulong now, bool publicationPending = false)
            => _deliveryPending = publicationPending || now - _start >= SliceUsec;

        internal bool AdmitPlan(ulong now, ref int waited)
        {
            if (_planned || (waited < 2 && (now - _start >= SliceUsec || (Animating || Delivering) && waited == 0)))
            {
                waited++;
                return false;
            }
            waited = 0;
            _planned = true;
            return true;
        }
    }

    /// <summary>
    /// 本地对局启动器。内嵌大厅宿主与两条客户端会话通过内存队列通信。
    ///
    /// 为什么要这么做（用户 2026-10-27 定）：单机热座（一个进程两套 UI、点谁算谁）无法验证联机链路的
    /// 真实行为，且热座逻辑与联机逻辑是两份实现。改为"本地服务器 + 双客户端"后：
    ///   · 规则只在服务端跑一份（`MatchHost`），客户端只做快照投影——与真实联机**完全同一条代码路径**；
    ///   · `F1/F2` 切视角（`ArenaOl.SwitchViewSeat`）、空格=当前行动权玩家让过（`PassAsPriority`）才有意义；
    ///   · 热座战场 `Arena` 全族（约 6,000 行）随之可以删除（批 4）。
    ///
    /// 生命周期（本类挂 `GameManager` 子树，随进程存活、不随切场景释放）：
    ///   `Start()` → 起内嵌服务端 → 建 2 条 `ClientSession` → 自动走完 `Hello → CreateRoom → JoinRoom`
    ///   → **停在 `WaitingDecks`（等玩家在单机房间页给两个座位各选一份卡组）**
    ///   → 玩家点「开始」调 `BeginMatch()` → `SelectDeck ×2 → SetReady ×2 → StartMatch`
    ///   → 房间进入 `InMatch` → 切到 `OnlineArena` 场景（`OnlineArenaEntry` 把两条会话交给 `ArenaOl`）。
    ///
    /// 【为什么中间要停一拍（2026-10-29 用户口径）】原实现点「单机测试模式」后一路自动开局，
    /// 双方卡的组都是"上次使用的卡组"，玩家无法在开打前分别指定 P1/P2 的卡组。
    /// 现在插入一个与联机房间同款的**单机房间页**（`Scenes/Net/LocalRoomOl.tscn`）：
    /// 两个座位各自一个卡组下拉框、没有「准备」按钮、选好卡组点「开始对战」直接进战场。
    /// 卡组仍然**由服务端校验**（`LobbyServer.HandleSelectDeck`），本类只负责转发与汇总，不裁决。
    ///
    /// 每帧先推进内嵌宿主，再轮询两个客户端并运行 Bot。`OnlineArenaEntry` 不重复推进本地会话。
    /// </summary>
    public partial class LocalMatchLauncher : Node
    {
        /// <summary>挂到 `GameManager` 子树时的节点名。</summary>
        public const string NodeName = "LocalMatchLauncher";
        public const string Seat1Name = "玩家甲";
        public const string Seat2Name = "玩家乙";

        /// <summary>单个阶段的超时（秒）。正常握手 + 建房 + 开局在 1 秒内完成，20 秒只是兜底防挂死。</summary>
        private const double StageTimeoutSeconds = 20.0;
        /// <summary>房间初始地区数（与既有 `SetupInitialAreas(3)` 口径一致）。</summary>
        private const int InitialAreaCount = 3;

        private enum Stage
        {
            Idle,
            Connecting,        // 等两条会话 Hello 应答
            CreatingRoom,      // 座位1 建房
            JoiningRoom,       // 座位2 加入
            WaitingDecks,      // 双方已入房，等玩家在单机房间页给两个座位各选一份卡组（**不计超时**）
            SubmittingDecks,   // 两侧提交卡组
            WaitingReady,      // 两侧准备
            StartingMatch,     // 房主开始对局
            InMatch,           // 已进战场（保持 Poll，直到 Stop）
            Failed,
        }

        private static LocalMatchLauncher _instance;

        /// <summary>当前活着的启动器（未启动/已释放时为 null）。</summary>
        public static LocalMatchLauncher Instance
        {
            get
            {
                if (_instance == null) return null;
                if (!GodotObject.IsInstanceValid(_instance)) { _instance = null; return null; }
                return _instance;
            }
        }

        /// <summary>本进程是否正处于"本地对局"（启动中或进行中）。</summary>
        public static bool IsActive
        {
            get
            {
                var inst = Instance;
                if (inst == null) return false;
                return inst._stage != Stage.Idle && inst._stage != Stage.Failed;
            }
        }

        /// <summary>本进程是否已在本地对局中（战场已可挂载）。</summary>
        public static bool IsInLocalMatch => Instance != null && Instance._stage == Stage.InMatch;

        /// <summary>本进程是否正停在"单机房间页"阶段（双方已入房，等玩家给两个座位选卡组）。</summary>
        public static bool IsWaitingDecks => Instance != null && Instance._stage == Stage.WaitingDecks;

        /// <summary>
        /// 进入对局时是否自动切到 `OnlineArena` 场景。
        /// **仅测试置 false**：单测在 `TestsRunner` 里手动 Pump，不能真的切场景（会拆掉测试运行器）。
        /// </summary>
        public static bool AutoEnterArena { get; set; } = true;

        /// <summary>
        /// 【诊断/冒烟】进入单机房间页后**自动用默认卡组点「开始」**（`--wp-auto=local` 置位，一次性消费）。
        ///
        /// 为什么需要：`--wp-auto=local` 是"生产入口无头冒烟"的唯一开关，它必须能在没有鼠标的
        /// headless 环境里把「进房间 → 选卡组 → 开始 → 进战场」整条链走完；否则冒烟会停在房间页
        /// （看起来像"卡住了"）。正常游玩恒为 false，玩家自己点「开始对战」。
        /// </summary>
        public static bool AutoBeginWithDefaultDecks { get; set; }

        // ==================== 状态 ====================

        private ClientSession _seat1;
        private ClientSession _seat2;
        private LobbyServerHost _host;
        private Stage _stage = Stage.Idle;
        private double _stageElapsed;
        private string _roomId;
        private Action<string> _onFailed;
        private bool _stopping;

        private RoomState _room1;
        private RoomState _room2;

        /// <summary>座位1 会话（视角 F1 = 玩家甲）。未启动时为 null。</summary>
        public ClientSession Seat1 => _seat1;
        /// <summary>座位2 会话（视角 F2 = 玩家乙）。未启动时为 null。</summary>
        public ClientSession Seat2 => _seat2;
        internal LobbyServerHost Host => _host;

        /// <summary>
        /// 【人机对战】座位2 是否交给 Bot 操作。由单机房间页的「座位2 由电脑操作」勾选框置位（开局前有效）。
        ///
        /// 为什么挂在这里而不是另起一条启动路径：本地对局已经是"内嵌服务端 + 两条真实会话"，
        /// 人机对战跟双人热座**只差"谁来回座位2 的决策"**——大厅流程（选卡组/准备/开局）本来就由本类代跑，
        /// 所以只需在进对局后把 `SmartBotClient` 挂到 `_seat2` 上（`autoLobby=false` 跳过大厅、
        /// `autoPoll=false` 因为会话本来就由本类每帧驱动，重复 Poll 同一 peer 会丢包）。
        /// </summary>
        public bool Seat2IsBot { get; set; }

        /// <summary>
        /// 【双 Bot 对战/观战】座位1 是否也交给 Bot。由单机房间页的「座位1 由电脑操作」勾选框置位。
        ///
        /// 用途：**不需要人参与的整局对战**——两个座位都由 <see cref="SmartBotClient"/> 驾驶，
        /// 玩家只是"看"，用于验证"Bot 能不能把一局正常打下去"（这是调试 Bot 决策最快的手段：
        /// 玩家自己坐一边时，节奏被自己的点击节奏拖着，看不到 Bot 的真实连续行为）。
        ///
        /// 与 <see cref="Seat2IsBot"/> 可独立开关：只开座位1 ＝ 玩家当"后手"；两个都开 ＝ 观战。
        /// </summary>
        public bool Seat1IsBot { get; set; }

        /// <summary>两个座位都由 Bot 操作（观战模式）。</summary>
        public bool BothSeatsAreBots => Seat1IsBot && Seat2IsBot;

        /// <summary>某座位是否由 Bot 驾驶（供战场页判断"要不要弹决策窗 / 要不要接受人类输入"）。</summary>
        public bool IsBotSeat(int seat)
            => (seat == 1 && Seat1IsBot) || (seat == 2 && Seat2IsBot);

        internal SoloChallenge.Rival Challenge { get; set; }
        public BotDifficulty Seat1BotDifficulty { get; set; }
        public BotDifficulty Seat2BotDifficulty { get; set; }

        /// <summary>
        /// 【诊断/冒烟】进房间页后**自动勾上**「座位2 由电脑操作」（`--wp-auto=botmatch` 置位，一次性消费）。
        ///
        /// 与 <see cref="AutoBeginWithDefaultDecks"/> 同款用途：无鼠标环境（headless 冒烟）也要能把
        /// "单机 → 房间页 → 勾人机 → 开始 → Bot 接管座位2"整条链走完；正常游玩恒为 false。
        /// </summary>
        public static bool AutoBotSeat2 { get; set; }

        /// <summary>
        /// 【诊断/冒烟】进房间页后**自动勾上**「座位1 也由电脑操作」（`--wp-auto=botvsbot` 置位，一次性消费）。
        /// 与 <see cref="AutoBotSeat2"/> 合用时＝双 Bot 观战：无鼠标环境也能跑"两个 Bot 自己打完一局"。
        /// </summary>
        public static bool AutoBotSeat1 { get; set; }

        /// <summary>座位2 的 Bot（仅 `Seat2IsBot` 且已开局时非 null；诊断与测试观测用，保留原名字以兼容既有用例）。</summary>
        public SmartBotClient Bot { get; private set; }

        /// <summary>座位1 的 Bot（仅 `Seat1IsBot` 且已开局时非 null）。</summary>
        public SmartBotClient Seat1Bot { get; private set; }

        /// <summary>本地房间号（建房应答后回填）。</summary>
        public string RoomId => _roomId;
        /// <summary>最近一次失败原因（成功时为 null）。</summary>
        public string LastError { get; private set; }

        /// <summary>当前阶段的中文名（房间页用来显示"连接中/建房中/等待选卡组/正在开始…"）。</summary>
        public string StageName => StageLabel(_stage);

        /// <summary>是否已失败（房间页据此显示错误并只留「返回主菜单」）。</summary>
        public bool IsFailed => _stage == Stage.Failed;

        /// <summary>是否为「等玩家选卡组」阶段（实例版，房间页拿到实例后直接用，避免再判一次静态 Instance）。</summary>
        public bool IsWaitingDecksStage => _stage == Stage.WaitingDecks;

        /// <summary>是否已进入对局（实例版；与静态 <see cref="IsInLocalMatch"/> 同义）。</summary>
        public bool IsInMatchStage => _stage == Stage.InMatch;

        // ==================== 单机房间页接口（给 `LocalRoomOl` 用） ====================
        private string _seat1DeckPath, _seat2DeckPath;
        private BotMatchPlayStatistics _playStatistics;
        private HumanDemonstration _demo;
        internal string DemoTestFolder { get; set; }
        public string BotPlayReportPath { get; private set; }
        internal int ConfirmedBotPlays(int seat) => _playStatistics?.TotalForSeat(seat) ?? 0;
        internal int ConfirmedBotCharacterPlays => _playStatistics?.CharacterPlayTotal ?? 0;
        //
        // 【为什么房间页不直接订阅 `ClientSession` 的事件】两条会话的 Poll 归本类独占
        // （同一个 WebSocket peer 一帧只能 poll 一次，见类头）。房间页只做"读状态 + 发请求"，
        // 状态由本类在 Pump 时更新，避免出现两个节点各自持有半份房间状态而漂移。
        // 也正因为不订阅，房间页切走时不需要反订阅（不存在悬空回调）。

        /// <summary>
        /// 取某个座位**自己视角**下的卡组状态（`null` = 该座位尚未入房）。
        ///
        /// 【关键】`RoomState.ForViewer` 会把**对手**的卡组名/张数/违规原因裁掉（联机 D7 口径）。
        /// 单机两个座位都在本进程，所以座位1 读 `_room1.SeatState(1)`、座位2 读 `_room2.SeatState(2)`——
        /// 各自都是"本人视角"，因此两个座位的卡组信息都能真实显示，不需要放宽服务端的可见性规则。
        /// </summary>
        public RoomSeatState DeckStateOfSeat(int seat)
        {
            var room = seat == 2 ? _room2 : _room1;
            return room?.SeatState(seat);
        }

        /// <summary>
        /// 为某个座位提交卡组（服务端权威校验，结果异步体现在 <see cref="DeckStateOfSeat"/> 上）。
        /// 仅在 <see cref="WaitingDecks"/> 阶段可用；失败返回 false 并给出可直接展示的原因。
        /// </summary>
        public bool SubmitDeckForSeat(int seat, string path, out string error)
        {
            error = null;
            if (_stage != Stage.WaitingDecks)
            {
                error = "当前阶段不能更换卡组。";
                return false;
            }
            var session = seat == 2 ? _seat2 : _seat1;
            if (session == null) { error = $"座位{seat} 会话不可用。"; return false; }
            if (string.IsNullOrEmpty(path)) { error = "未选择卡组。"; return false; }

            var deck = DeckListLoader.Load(path);
            if (deck == null) { error = $"卡组文件无法读取：{path}"; return false; }

            if (seat == 2) _seat2DeckPath = path;
            else _seat1DeckPath = path;

            session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SelectDeck,
                DeckName = deck.DeckName,
                DeckJson = DeckListLoader.ToJsonText(deck),
            });
            return true;
        }

        /// <summary>两个座位是否都已提交**且通过服务端校验**（房间页据此启用「开始对战」）。</summary>
        public bool BothDecksReady
        {
            get
            {
                var a = DeckStateOfSeat(1);
                var b = DeckStateOfSeat(2);
                return a != null && b != null && a.HasDeck && a.DeckValid && b.HasDeck && b.DeckValid;
            }
        }

        /// <summary>
        /// 单机房间页点「开始对战」：给两个座位各提交一份卡组（若传 `null` 则沿用已提交/解析默认），
        /// 然后交给状态机走 `提交卡组 → 双方准备 → 房主开始` —— **没有「准备」按钮**，
        /// 「准备」在这里是开局流程的内部一步，玩家不需要理解它（服务端要求 Ready 才能开局）。
        /// </summary>
        /// <param name="seat1DeckPath">座位1（玩家甲）卡组路径；为空表示"用该座位已提交的，否则用默认卡组"。</param>
        /// <param name="seat2DeckPath">座位2（玩家乙）卡组路径；同上。</param>
        public bool BeginMatch(string seat1DeckPath, string seat2DeckPath, out string error, int? seed = null)
        {
            error = null;
            if (_stage != Stage.WaitingDecks)
            {
                error = $"当前阶段无法开始对局（{StageName}）。";
                return false;
            }
            if (Challenge != null && (Seat1IsBot || !Seat2IsBot ||
                seat2DeckPath != Challenge.Deck.DeckPath || !Challenge.CanPlay((int)Seat2BotDifficulty)))
            {
                error = "挑战对手或难度无效，请重新选择。";
                return false;
            }
            if (!EnsureDeck(1, seat1DeckPath, out error)) return false;
            if (!EnsureDeck(2, seat2DeckPath, out error)) return false;

            if (seed.HasValue)
            {
                // 和联机房间走相同的设置流程，等双席看到新种子后再自动准备。
                _room1 = _room2 = null;
                _seat1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetSeed, RoomSettings = new RoomSettings { Seed = seed } });
            }
            StartWithSubmittedDecks(seat1DeckPath, seat2DeckPath);
            return true;
        }

        private void StartWithSubmittedDecks(string seat1DeckPath, string seat2DeckPath)
        {
            // Wait until the player commits both decks. Cover the host and both projections.
            if (AutoEnterArena) WebArenaOpening.OnSceneChange(true);

            GD.Print($"[LocalMatchLauncher] 玩家已确认卡组：座位1={DescribeDeckPath(seat1DeckPath)}，"
                     + $"座位2={DescribeDeckPath(seat2DeckPath)}，开始开局流程");

            // 【人机 / 双 Bot】必须在"开局流程"之前把 Bot 挂上：服务端在建局的同一拍就会下发
            // 调度（Mulligan）决策请求，晚挂一步就要等服务端超时。
            if (Seat1IsBot) EnsureSeatBot(1);
            if (Seat2IsBot) EnsureSeatBot(2);

            _host.LocalFactory.ConfigureLocalBots = ConfigureLocalBots;
            _host.LocalFactory.ReplayInspection = ReplayInspection;
            _host.LocalFactory.CreateTrainingTrace = room =>
                AutoEnterArena && !UsesSave && Seat1IsBot != Seat2IsBot && TrainingClientQueue.Enabled
                ? TrainingClientQueue.Open(room, Seat1IsBot, Seat2IsBot,
                    (Seat1IsBot ? Seat1BotDifficulty : Seat2BotDifficulty).ToString(),
                    Challenge != null ? "challenge" : "solo") : null;
            Enter(Stage.SubmittingDecks);
        }

        /// <summary>把 Bot 挂到座位2（幂等）。托管模式：不自己 Poll 传输层、不跑大厅流程。</summary>
        private void EnsureBot() => EnsureSeatBot(2);

        /// <summary>
        /// 把 Bot 挂到指定座位（幂等）。托管模式：`autoLobby=false`（大厅由本类代跑）、
        /// `autoPoll=false`（会话由本类每帧驱动，重复 Poll 同一 peer 会丢包）。
        /// </summary>
        private void EnsureSeatBot(int seat)
        {
            var session = seat == 1 ? _seat1 : _seat2;
            if (session == null) return;
            if ((seat == 1 ? Seat1Bot : Bot) != null) return;
            var difficulty = seat == 1 ? Seat1BotDifficulty : Seat2BotDifficulty;
            var path = seat == 1 ? _seat1DeckPath : _seat2DeckPath;
            var release = BotRelease.Resolve(path, difficulty);
            string archetype = BotTactics.DecisionStyle(release.Strategy,
                BotDeckCatalog.BaseStyle(BotDeckCatalog.ProfileIdOf(path)));
            bool plan = BotCurvePlanner.IsCurve(release.Strategy);
            string deckJson = plan ? FileAccess.GetFileAsString(path).TrimStart('\uFEFF') : null;

            var bot = new SmartBotClient(session, isHost: seat == 1, deckPath: null, autoLobby: false, autoPoll: false)
            {
                Verbose = true,
                Tag = seat == 1 ? "P1" : "P2",
                ReadStatistics = () => _playStatistics?.Decisions,
                RestoredInspection = () => _restoredHands[seat],
                PauseAnswers = () => BotsPaused,
                ReadRemainingShields = archetype == "white-anglican" ? view => ReadLocalShieldCount(view, seat) : null,
                Archetype = archetype,
                Throne = BotTactics.UsesThrone(release.Strategy),
                Survival = BotCurvePlanner.SurvivalOptions(release.Strategy),
                Parameters = release.Parameters,
                DeckJson = deckJson,
                PlanCurve = plan,
                PlanOptions = BotCurvePlanner.Options(release.Strategy),
                CurveGoals = plan ? BotCurvePlanner.PrintedGoals(deckJson) : null,
                Release = release,
                Difficulty = difficulty,
            };
            if (seat == 1) Seat1Bot = bot; else Bot = bot;
            GD.Print($"[BotRelease] seat={seat} id={BotDeckCatalog.ProfileIdOf(path)} level={difficulty} version={release.Version} fallback={release.Fallback ?? "none"} strategy={release.Strategy}");

            string mode = BothSeatsAreBots ? "双 Bot 对战" : "人机对战";
            GD.Print($"[LocalMatchLauncher] 座位{seat} 已交给 Bot（{bot.Difficulty}，会话座位 {bot.MySeat}），{mode}就绪");
        }

        private int? ReadLocalShieldCount(GameSnapshot view, int seat)
        {
            if (view?.View?.ViewerPlayerId != seat || _room1?.Phase != RoomPhase.InMatch ||
                _host?.Lobby?.GetRoom(_room1.RoomId)?.Match is not MatchHost match ||
                match.Game?.TurnManager is not { } turn || view.TurnCount != turn.TurnCount ||
                view.CurrentPhase != (int)turn.CurrentPhase || view.PriorityPlayerId != turn.PriorityPlayerId) return null;
            // Only the Bot's own count, never deck order or the human seat's hidden cards.
            int remaining = 0;
            foreach (var card in match.Game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, seat))
                if (card.PlayerTemplate?.UID == "JC078_guangnengdun") remaining++;
            return remaining;
        }

        /// <summary>确保某座位有卡组：显式路径 → 总是重提（玩家可能刚改过）；空路径 → 已通过校验则不重提。</summary>
        private bool EnsureDeck(int seat, string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path))
            {
                var st = DeckStateOfSeat(seat);
                if (st != null && st.HasDeck && st.DeckValid) return true;
                if (!TryResolveDeck(null, out _, out var resolved, out var resolveError))
                {
                    error = resolveError;
                    return false;
                }
                path = resolved;
            }
            return SubmitDeckForSeat(seat, path, out error);
        }

        private static string DescribeDeckPath(string path)
            => string.IsNullOrEmpty(path) ? "（沿用已提交/默认）" : DeckCatalog.DisplayName(path);

        // ==================== 启动 / 停止 ====================

        /// <summary>
        /// 启动本地对局。挂载内嵌宿主与客户端后，由帧循环推进建房和入房。
        /// 返回 false 时 <paramref name="error"/> 给出可直接展示给玩家的原因。
        ///
        /// 本方法**不解析卡组**：卡组由单机房间页（`LocalRoomOl`）给两个座位分别选择，
        /// 选择后在房间页点「开始对战」才走 <see cref="BeginMatch"/>（见类头说明）。
        /// </summary>
        /// <param name="onFailed">异步阶段失败回调（启动器已自动清理；调用方只需提示玩家）。</param>
        public static bool Start(out string error, Action<string> onFailed = null)
        {
            error = null;

            // 幂等：已在启动/进行中则不重复起服务端（重复点「单机测试模式」不会开第二局）
            var existing = Instance;
            if (existing != null)
            {
                if (existing._stage != Stage.Failed) return true;
                existing.Stop();
            }

            // 【重开局崩溃修复 · 必须在任何 ResourceLoader.Load 之前】同步排空一次（受 `_pending` 门控，
            // 首局零开销；有上一局残留时在 Load 前先终结干净）。
            DrainRefCountedFinalizers();

            var parent = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            if (parent == null)
            {
                error = "场景树不可用，无法挂载本地对局启动器";
                return false;
            }

            var node = new LocalMatchLauncher
            {
                Name = NodeName,
                _onFailed = onFailed,
            };
            parent.AddChild(node);                     // 触发 _Ready（登记静态实例）

            // 【重开局崩溃修复 · 延迟兜底】本帧末尾（上一局 `TeardownArena` 的 `QueueFree` 与
            // `GoToStateDeferred(MainMenu)` 在**帧末**才真正释放）再无条件排空一次孤儿包装，
            // 收掉同步排空时还挂着树、GC 收不走的残留（见 <see cref="DeferredDrainFinalizers"/>）。
            node.CallDeferred(nameof(LocalMatchLauncher.DeferredDrainFinalizers));

            if (!node.Boot(out var bootError))
            {
                node.Stop();
                error = bootError;
                return false;
            }
            return true;
        }

        /// <summary>停止本地对局（拆两条会话 + 释放内嵌服务端 + 自摘节点）。幂等。</summary>
        public void Stop()
        {
            if (_stopping) return;
            _stopping = true;
#if GODOT_WEB
            WebArenaOpening.OnSceneChange(false);
            System.Array.Clear(_openingAssets);
#endif
            try
            {
                FinishBotPlayStatistics(_room1?.MatchSummary?.WinnerSeat);
                DetachSeatEvents();
                Bot = null;                       // 会话即将释放，Bot 跟着丢弃（它非 Node，无需显式销毁）
                Seat1Bot = null;
                try { _seat1?.Dispose(); } catch { /* 已释放则忽略 */ }
                try { _seat2?.Dispose(); } catch { /* 已释放则忽略 */ }
                _seat1 = null;
                _seat2 = null;
                _room1 = null;
                _room2 = null;
                _roomId = null;
                _stage = Stage.Idle;
                _host?.Shutdown();
            }
            finally
            {
                _stopping = false;
            }

            if (_instance == this) _instance = null;
            if (GodotObject.IsInstanceValid(this)) QueueFree();
            GD.Print("[LocalMatchLauncher] 本地对局已停止");
        }

        /// <summary>仅在运行时停止（收口点用，避免各处重复判空）。</summary>
        public static void StopIfRunning()
        {
            var inst = Instance;
            inst?.Stop();
        }

        /// <summary>
        /// 【重开局崩溃修复】把上一局遗留的 RefCounted 终结器排空。
        /// 机理、症状与"为什么必须在 Load 之前"见 <see cref="RefCountedFinalizerGuard"/>。
        ///
        /// 同步版（受 `_pending` 门控，首局零开销），在 <see cref="Start"/> 里于任何 `ResourceLoader.Load`
        /// 之前调用一次。它**只兜底已彻底释放的残留**——上一局 `QueueFree`/场景切换在帧末才真正释放的那批
        /// 包装此刻还挂着树、GC 收不走。真正收它们的见 <see cref="DeferredDrainFinalizers"/>。
        /// </summary>
        private static void DrainRefCountedFinalizers() => RefCountedFinalizerGuard.Drain();

        /// <summary>
        /// 【2026-11-04 加固 · 延迟兜底排空】由 <see cref="Start"/> 通过 `CallDeferred` 在本帧末尾调用。
        ///
        /// 此时上一局的 `TeardownArena().QueueFree()` 与 `GoToStateDeferred(MainMenu)`（都是**延迟**到帧末执行）
        /// 已经真正释放了战场子树，那些 100+ 张 `CardUI`/卡图包装才变得可回收；**无条件** `DrainNow()`
        /// 把这批"首轮同步排空收不走"的孤儿包装在二次 Load 之前终结干净（不受 `_pending` 门控，
        /// 即使首轮 `Drain()` 已把标记清掉也照样兜底）。
        /// </summary>
        private void DeferredDrainFinalizers() => RefCountedFinalizerGuard.DrainNow();

        // ==================== 节点生命周期 ====================

        public override void _Ready()
        {
            _instance = this;
        }

#if GODOT_WEB
        // 本地双座位在分帧装配结束前保持初始状态，避免首份快照被 Bot 行动覆盖。
        internal bool PreparingArena { get; set; }
        private readonly MatchFrameBudget _budget = new();
        private LocalMatchTransport _localTransport;
        internal void SetPresentationBusy(bool value) => _budget.Animating = value;
        private ulong _deliveredFrame = ulong.MaxValue;
        internal bool ReservePresentationFrame() => _stage == Stage.InMatch &&
            _deliveredFrame == Engine.GetProcessFrames() && _budget.ReservePresentation(Time.GetTicksUsec());
#endif
#if GODOT_WEB
        private Control _openingCards;
        private PackedScene _openingScene;
        // Keep resources cached across the handoff to ArenaOl._Ready.
        private readonly Resource[] _openingAssets = new Resource[10];
        private int _nextOpeningAsset;
        private static bool _choiceRequestWarmed;
        private bool _yieldedMatchStart, _mountNextFrame;

        private void WarmOpeningAsset()
        {
            int index = _nextOpeningAsset++;
            string path = index switch
            {
                0 => "res://Scenes/Net/ArenaOl.tscn",
                1 => Script.UI.ArenaBackdrop.PlayerZoneImage,
                2 => "res://Scenes/UI/AreaSlot.tscn",
                3 => "res://Scenes/UI/AreaCardUI.tscn",
                7 => "res://Scenes/UI/CouncilCardUI.tscn",
                8 => "res://Scenes/UI/StackEntryUI.tscn",
                9 => "res://Scenes/UI/StackArrow.tscn",
                _ => Script.UI.ArenaBackdrop.AreaImage(index - 3)
            };
            _openingAssets[index] = ResourceLoader.Load(path);
        }

        internal Control TakeOpeningCards()
        {
            var reserve = _openingCards;
            _openingCards = null;
            _openingScene = null;
            reserve?.GetParent()?.RemoveChild(reserve);
            return reserve;
        }
#endif

        public override void _Process(double delta)
        {
#if GODOT_WEB
            ulong start = Time.GetTicksUsec();
#endif
            PumpOnce(delta);
#if GODOT_WEB
            if (WebPerfParams.SnapshotPerf && Time.GetTicksUsec() - start >= 4000)
                WebDiagnostics.Mark("room.pump", $"{Time.GetTicksUsec() - start}");
            // Use only existing room frames. Never hold a ready match for a card.
            if (!AutoEnterArena || _stage is Stage.Idle or Stage.Failed or Stage.InMatch ||
                Time.GetTicksUsec() - start >= 2000) return;
            // 首次请求会构建 JSON 字段元数据。仅在房间空闲帧初始化，不入队、不创建真实选择。
            if (!_choiceRequestWarmed)
            {
                _choiceRequestWarmed = true;
                if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("room.choiceWarm");
                _ = ChoiceSerializer.Serialize(new ChoiceRequest { RequestKind = ChoiceRequest.Kind.SelectTriggerOrder });
                if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("room.choiceReady");
                return;
            }
            if (_nextOpeningAsset < 2 || (_openingCards?.GetChildCount() ?? 0) >= 7)
            {
                if (_nextOpeningAsset < _openingAssets.Length) WarmOpeningAsset();
                return;
            }
            if (_openingCards == null)
            {
                _openingCards = new Control { Visible = false, ProcessMode = ProcessModeEnum.Disabled,
                    MouseFilter = Control.MouseFilterEnum.Ignore };
                AddChild(_openingCards);
            }
            _openingScene ??= ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            // 快速开局可用的房间帧很少。只在首张预热后仍有余量时再做一张，
            // 不为补满储备延迟对局，也不复用已绑定过实例、动画或高亮的旧节点。
            for (int i = 0; i < 2 && _openingCards.GetChildCount() < 7; i++)
            {
                var card = _openingScene.Instantiate<Script.UI.CardUI>();
                _openingCards.AddChild(card);
                card.PrepareBattlePlate();
                if (Time.GetTicksUsec() - start >= 2000) break;
            }
#endif
        }

        /// <summary>
        /// 推进一帧：Poll 两条会话 + 状态机。
        ///
        /// 【为什么单独暴露】`TestsRunner` 的套件是**同步执行**的（在 `_Ready` 里跑完就 quit），
        /// 引擎不会调 `_Process`；单测要验证"起服务端 → 建房 → 开局"这条异步链，只能自己手动 Pump。
        /// 生产路径下 `_Process` 就是本方法（不存在第二份实现）。
        /// </summary>
        public void PumpOnce(double delta)
        {
#if GODOT_WEB
            if (_reportSteps != null)
            {
                ulong reportStart = Time.GetTicksUsec();
                AdvanceReport(false);
                if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("stats.step", $"{Time.GetTicksUsec() - reportStart}");
            }
#endif
            if (_stage == Stage.Idle || _stage == Stage.Failed) return;

#if GODOT_WEB
            if (PreparingArena) return;
            if (_mountNextFrame)
            {
                _mountNextFrame = false;
                if (_stage == Stage.StartingMatch && _room1?.Phase == RoomPhase.InMatch)
                {
                    AdvanceStage();
                    return;
                }
            }
            bool starting = _stage == Stage.StartingMatch && AutoEnterArena;
            ulong startUsec = starting ? Time.GetTicksUsec() : 0;
            if (starting && WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("room.start.host");
            var budget = _stage == Stage.InMatch ? _budget : null;
            if (budget != null)
            {
                if (budget.ConsumePresentation(delta))
                {
                    if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("room.present");
                    return;
                }
                if (budget.Begin(delta, Time.GetTicksUsec(), out double elapsed))
                {
                    _localTransport.YieldAfterPublication = true;
                    _host?._Process(elapsed);
                    if (_stage == Stage.InMatch && budget.DeferDelivery(Time.GetTicksUsec(), _localTransport.HasTrailingPublication))
                        return;
                }
                // Flush before either client polls, and before another host tick.
                // Never move the choice prompt ahead of its required snapshot.
                if (_localTransport.HasTrailingPublication)
                {
                    _localTransport.FlushTrailingPublication();
                    // No new host poll until both clients have received this publication.
                    if (budget.YieldAfterProjection(Time.GetTicksUsec()))
                    {
                        if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.yield");
                        return;
                    }
                }
            }
            else
#endif
                _host?._Process(delta);
#if GODOT_WEB
            if (starting)
            {
                if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("room.start.hosted");
                // Keep both seat deliveries together, but let the browser present a frame
                // between a costly match creation and mounting the arena.
                if (!_yieldedMatchStart && Time.GetTicksUsec() - startUsec >= 8000)
                {
                    _yieldedMatchStart = true;
                    return;
                }
            }
#endif
            // 两条会话都由本类驱动（`OnlineArenaEntry` 在本地模式下不再 Poll，见其 `_localMode` 分支）。
            _seat1?.Poll();
            _seat2?.Poll();

            if (BotsPaused)
            {
                if (_stage == Stage.StartingMatch) AdvanceStage();
                return;
            }
            // 【人机 / 双 Bot】Bot 跟着本类每帧推进一步（它自己不 Poll 传输层，见 `Seat2IsBot` 说明）。
            // 放在两条会话都 Poll 完之后：这一帧收到的快照已经落地，Bot 的决策当帧就能上行。
            // 两个 Bot 顺序驱动（座位1 先）：两条会话各自独立，顺序不影响正确性，只影响同帧内的相对先后。
#if GODOT_WEB
            if (budget != null) _deliveredFrame = Engine.GetProcessFrames();
            if (Seat1Bot != null) Seat1Bot.Budget = budget;
            if (Bot != null) Bot.Budget = budget;
            // Give a deferred seat first access to the next planning slot.
            if ((Bot?.WaitedFrames ?? 0) > (Seat1Bot?.WaitedFrames ?? 0))
            {
                Bot.Poll(delta);
                Seat1Bot?.Poll(delta);
            }
            else
#endif
            {
                Seat1Bot?.Poll(delta);
                Bot?.Poll(delta);
            }

            // 【为什么 InMatch 不参与超时计时】InMatch 是本状态机的**成功终态**：
            // 进到这一阶段后不会再有下一个阶段，`_stageElapsed` 只增不减，20 秒后必然触发
            // "启动超时"并把一局**已经在正常运行**的对局连同两条会话一起拆掉
            //（真机冒烟实测：对局正常开始、战场已按快照重建，第 20 秒被自己判超时）。
            // 所以超时只约束"过渡阶段"，终态一律不计时。
            //
            // 【WaitingDecks 同理】那是"等玩家在房间页选卡组"的**人机交互等待**，
            // 快慢由玩家决定（翻卡组、试读卡片都可能耗上几分钟），绝不能用启动超时去催。
            if (_stage != Stage.InMatch && _stage != Stage.WaitingDecks)
            {
                _stageElapsed += delta;
                if (_stageElapsed > StageTimeoutSeconds)
                {
                    Fail($"本地对局启动超时（卡在阶段「{StageLabel(_stage)}」，已等待 {StageTimeoutSeconds:0} 秒）。"
                         + "请检查卡组校验结果或返回后重试。");
                    return;
                }
            }

#if GODOT_WEB
            // Both seats now own the opening state. Avoid mounting the scene in
            // the same frame as an expensive initial client projection.
            if (starting && _stage == Stage.StartingMatch && _room1?.Phase == RoomPhase.InMatch &&
                Time.GetTicksUsec() - startUsec >= 8000)
            {
                _mountNextFrame = true;
                if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("room.start.projected");
                return;
            }
#endif
            AdvanceStage();
        }

        public override void _ExitTree()
        {
            FinishBotPlayStatistics(_room1?.MatchSummary?.WinnerSeat);
            DetachSeatEvents();
            try { _seat1?.Dispose(); } catch { /* 忽略 */ }
            try { _seat2?.Dispose(); } catch { /* 忽略 */ }
            _seat1 = null;
            _seat2 = null;
            if (_instance == this) _instance = null;
            base._ExitTree();
        }

        // ==================== 装配 ====================

        /// <summary>建立两条客户端会话并进入握手段。失败返回 false 并给出原因（调用方负责清理）。</summary>
        private bool Boot(out string error)
        {
            error = null;
            try
            {
                var transport = new LocalMatchTransport();
#if GODOT_WEB
                _localTransport = transport;
#endif
                _host = new LobbyServerHost { Name = "LocalLobbyHost" };
                AddChild(_host);
                _host.SetProcess(false);
                if (!_host.Start(new ServerConfig(), transport))
                {
                    error = "无法启动本地对局宿主。";
                    return false;
                }
                _seat1 = ClientSession.ConnectLocal(transport, Seat1Name);
                _seat2 = ClientSession.ConnectLocal(transport, Seat2Name);
            }
            catch (Exception ex)
            {
                error = "建立本地客户端连接失败：" + ex.Message;
                return false;
            }

            AttachSeatEvents();
            Enter(Stage.Connecting);
            GD.Print("[LocalMatchLauncher] 本地对局启动中：已创建两个内存会话");
            return true;
        }

        private void AttachSeatEvents()
        {
            if (_seat1 != null)
            {
                _seat1.OnRoomState += OnSeat1RoomState;
                _seat1.OnLobbyResponse += OnSeat1LobbyResponse;
                _seat1.OnNotice += OnSeat1Notice;
                _seat1.OnDisconnected += OnSeat1Disconnected;
            }
            if (_seat2 != null)
            {
                _seat2.OnRoomState += OnSeat2RoomState;
                _seat2.OnLobbyResponse += OnSeat2LobbyResponse;
                _seat2.OnNotice += OnSeat2Notice;
                _seat2.OnDisconnected += OnSeat2Disconnected;
            }
        }

        /// <summary>反订阅（幂等）。`ClientSession` 的 `Dispose` 会清空自己的事件表，但显式反订阅可避免"释放前一刻"的重入。</summary>
        private void DetachSeatEvents()
        {
            _demo?.Finish(_room1?.MatchSummary?.WinnerSeat);
            _demo = null;
            if (_seat1 != null)
            {
                try
                {
                    _seat1.OnRoomState -= OnSeat1RoomState;
                    _seat1.OnLobbyResponse -= OnSeat1LobbyResponse;
                    _seat1.OnNotice -= OnSeat1Notice;
                    _seat1.OnDisconnected -= OnSeat1Disconnected;
                }
                catch { /* 已释放则忽略 */ }
            }
            if (_seat2 != null)
            {
                try
                {
                    _seat2.OnRoomState -= OnSeat2RoomState;
                    _seat2.OnLobbyResponse -= OnSeat2LobbyResponse;
                    _seat2.OnNotice -= OnSeat2Notice;
                    _seat2.OnDisconnected -= OnSeat2Disconnected;
                }
                catch { /* 已释放则忽略 */ }
            }
        }

        // ==================== 会话事件 ====================

        private void OnSeat1RoomState(RoomState state)
        {
            _room1 = state;
            if (state?.Phase == RoomPhase.InMatch)
            {
                var room = _host?.Lobby?.GetRoom(state.RoomId);
                if (room?.Match is MatchHost match)
                {
                    match.IncludeQuickResponseForecast = IsBotSeat;
                    if (_currentMatch != match)
                    {
                        _host.LocalFactory.LocalResume = null;
                        _onImportFailed = null;
                        _currentMatch = match;
                        match.BeforeRewind += EndObservation;
                        match.AfterRewind += PauseIfBotToAct;
                        if (UsesSave) PauseIfBotToAct();
                    }
                    if (!_observationEnded && !UsesSave && BothSeatsAreBots && _playStatistics == null && BotPlayReportPath == null)
                        _playStatistics = new BotMatchPlayStatistics(match, room);
#if !GODOT_WEB
                    if (!_observationEnded && !UsesSave && Seat1IsBot != Seat2IsBot && _demo == null && (AutoEnterArena || DemoTestFolder != null))
                    {
                        int human = Seat1IsBot ? 2 : 1;
                        _demo = HumanDemonstration.Open(human == 1 ? _seat1 : _seat2, match, human,
                            room.Seat(human)?.Deck, (Seat1Bot ?? Bot)?.Archetype,
                            Seat1IsBot ? Seat1BotDifficulty : Seat2BotDifficulty, DemoTestFolder);
                    }
#endif
                }
            }
            if (state?.Phase == RoomPhase.Finished)
            {
                if (RecordsChallenge && state.MatchSummary != null)
                    SoloChallenge.Finish(Challenge, Seat2BotDifficulty, state.MatchSummary.WinnerSeat);
                if (!Seat1IsBot) FinishDemo(state);
                FinishBotPlayStatistics(state.MatchSummary?.WinnerSeat, staged: true);
            }
        }

#if GODOT_WEB
        private System.Collections.Generic.IEnumerator<string> _reportSteps;

        private void AdvanceReport(bool drain)
        {
            if (_reportSteps == null) return;
            try
            {
                while (_reportSteps.MoveNext())
                {
                    if (_reportSteps.Current != null)
                    {
                        BotPlayReportPath = _reportSteps.Current;
                        GD.Print($"[LocalMatchLauncher] BOT 出牌统计已保存：{BotPlayReportPath}");
                        break;
                    }
                    if (!drain) return;
                }
            }
            catch (System.IO.IOException error)
            {
                GD.PrintErr($"[LocalMatchLauncher] {error.Message}");
            }
            _reportSteps.Dispose();
            _reportSteps = null;
        }
#endif
        private void FinishBotPlayStatistics(int? winnerSeat, bool staged = false)
        {
#if GODOT_WEB
            if (!staged) AdvanceReport(true);
#endif
            if (_playStatistics == null) return;
            try
            {
#if GODOT_WEB
                if (staged)
                {
                    _reportSteps = _playStatistics.SaveStages(winnerSeat).GetEnumerator();
                    return;
                }
#endif
                BotPlayReportPath = _playStatistics.Save(winnerSeat);
                GD.Print($"[LocalMatchLauncher] BOT 出牌统计已保存：{BotPlayReportPath}");
            }
            catch (System.IO.IOException error)
            {
                GD.PrintErr($"[LocalMatchLauncher] {error.Message}");
            }
            finally
            {
                _playStatistics.Dispose();
                _playStatistics = null;
            }
        }
        private void FinishDemo(RoomState state)
        {
            _demo?.Finish(state.MatchSummary?.WinnerSeat, state.MatchSummary?.Reason);
            _demo = null;
        }

        private void OnSeat2RoomState(RoomState state)
        {
            _room2 = state;
            if (!Seat2IsBot && state?.Phase == RoomPhase.Finished) FinishDemo(state);
        }

        private void OnSeat1LobbyResponse(LobbyResponse res) => LogResponse(1, res);
        private void OnSeat2LobbyResponse(LobbyResponse res) => LogResponse(2, res);

        private void LogResponse(int seat, LobbyResponse res)
        {
            if (res == null) return;
            if (res.Ok) return;
            GD.PrintErr($"[LocalMatchLauncher] 座位{seat} 的大厅请求被拒：{res.ErrorCode} {res.ErrorText}");
        }

        private void OnSeat1Notice(ServerNotice notice)
        {
            if (UsesSave && _stage == Stage.StartingMatch && notice?.Code == LobbyErrorCode.Internal)
                _importFailure = notice.Text ?? "无法还原存档。";
            LogNotice(1, notice);
        }
        private void OnSeat2Notice(ServerNotice notice) => LogNotice(2, notice);

        private void LogNotice(int seat, ServerNotice notice)
        {
            if (notice == null) return;
            GD.Print($"[LocalMatchLauncher] 座位{seat} 收到服务端通知：{notice.Text}");
        }

        private void OnSeat1Disconnected() => OnSeatDisconnected(1);
        private void OnSeat2Disconnected() => OnSeatDisconnected(2);

        private void OnSeatDisconnected(int seat)
        {
            if (_stopping) return;                        // 主动 Stop 时的正常断开
            if (_stage == Stage.Failed || _stage == Stage.Idle) return;
            Fail($"座位{seat} 的连接已断开（本地服务端可能已退出）");
        }

        // ==================== 状态机 ====================

        private void Enter(Stage stage)
        {
            _stage = stage;
            _stageElapsed = 0;
        }

        private void AdvanceStage()
        {
            switch (_stage)
            {
                case Stage.Connecting:
                    if (_seat1 == null || _seat2 == null) return;
                    if (!_seat1.IsHelloAcked || !_seat2.IsHelloAcked) return;
                    GD.Print("[LocalMatchLauncher] 两条会话均已登录大厅，开始建房");
                    _seat1.Send(new LobbyRequest
                    {
                        Kind = LobbyRequestKind.CreateRoom,
                        RoomSettings = new RoomSettings { InitialAreaCount = InitialAreaCount },
                    });
                    Enter(Stage.CreatingRoom);
                    break;

                case Stage.CreatingRoom:
                    if (_room1 == null || string.IsNullOrEmpty(_room1.RoomId) || _room1.ViewerSeat != 1) return;
                    _roomId = _room1.RoomId;
                    GD.Print($"[LocalMatchLauncher] 房间已建立：{_roomId}（房主=座位1），座位2 正在加入");
                    _seat2.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = _roomId });
                    Enter(Stage.JoiningRoom);
                    break;

                case Stage.JoiningRoom:
                    if (_room2 == null || _room2.ViewerSeat != 2) return;
                    // 【2026-10-29 用户口径】不再自动提交卡组/准备/开局：房间建好后**停在房间页**，
                    // 由玩家给 P1、P2 各选一份卡组，点「开始对战」才继续（见 BeginMatch）。
                    GD.Print("[LocalMatchLauncher] 双方均已入房，等待玩家在单机房间页为两个座位选择卡组");
                    Enter(Stage.WaitingDecks);
                    break;

                case Stage.WaitingDecks:
                    // 等人：**本阶段什么都不做**，只靠 `BeginMatch()` 推进（房间页按钮）。
                    // 会话仍每帧 Poll，所以玩家在房间页换卡组的校验结果能实时回来。
                    break;

                case Stage.SubmittingDecks:
                    {
                        // 卡组违规要立刻报错（`DeckValid` 对双方可见，`DeckError` 仅本人可见）
                        string invalid = FirstDeckError();
                        if (invalid != null) { Fail(invalid); return; }
                        if (!DeckAccepted(_room1, 1) || !DeckAccepted(_room2, 2)) return;
                        GD.Print("[LocalMatchLauncher] 双方卡组均通过校验，提交准备");
                        _seat1.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
                        _seat2.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
                        Enter(Stage.WaitingReady);
                        break;
                    }

                case Stage.WaitingReady:
                    if (_room1 == null || _room1.Phase != RoomPhase.Ready) return;
                    GD.Print("[LocalMatchLauncher] 房间进入 Ready，房主开始对局");
                    _seat1.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
#if GODOT_WEB
                    _yieldedMatchStart = false;
#endif
                    Enter(Stage.StartingMatch);
                    break;

                case Stage.StartingMatch:
                    if (_importFailure != null) { Fail(_importFailure); return; }
                    if (_room1 == null || _room1.Phase != RoomPhase.InMatch) return;
                    if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("room.start.ready");
                    Enter(Stage.InMatch);
                    GD.Print($"[LocalMatchLauncher] 本地对局已开始（房间 {_roomId}）：F1/F2 切视角，空格=当前行动权玩家让过");
                    // 延迟切场景：此处位于 `_Process`（节点处理期），直接 `ChangeSceneToFile` 会撞 "Parent node is busy"。
                    if (AutoEnterArena) GameManager.Instance?.GoToStateDeferred(GameManager.GameState.OnlineArena);
                    break;
            }
        }

        /// <summary>某座位的卡组是否已被服务端接受（本会话视角下自身座位的字段可见）。</summary>
        private static bool DeckAccepted(RoomState room, int seat)
        {
            var st = room?.SeatState(seat);
            return st != null && st.HasDeck && st.DeckValid;
        }

        /// <summary>取第一条卡组违规原因（仅本人可见，故分别在自己的房间视图里查）。</summary>
        private string FirstDeckError()
        {
            var a = _room1?.SeatState(1);
            if (a != null && !string.IsNullOrEmpty(a.DeckError)) return $"座位1 卡组校验失败：{a.DeckError}";
            var b = _room2?.SeatState(2);
            if (b != null && !string.IsNullOrEmpty(b.DeckError)) return $"座位2 卡组校验失败：{b.DeckError}";
            return null;
        }

        // ==================== 卡组 ====================

        /// <summary>
        /// 解析本局双方使用的卡组：
        /// 显式传入 > 本场已选（`GameManager.SelectedDeck` 内存态）> `SelectedDeckPath` > 上次使用/内置默认。
        ///
        /// 注意（与原热座单机的行为差异）：单机热座允许"硬编码卡组"，而**联机必须提交 JSON 卡组**，
        /// 故本地联机恒走 JSON；玩家没选过时用 `DeckSelection.ResolveDefault()`（上次使用 &gt; default_deck.json）。
        /// </summary>
        private static bool TryResolveDeck(string deckPath, out DeckList deck, out string resolvedPath, out string error)
        {
            deck = null;
            resolvedPath = null;
            error = null;

            var gm = GameManager.Instance;
            deck = gm?.SelectedDeck;
            if (deck != null)
            {
                resolvedPath = gm.SelectedDeckPath;
                return true;
            }

            string path = deckPath;
            if (string.IsNullOrEmpty(path) && gm != null && gm.UseSelectedDeck) path = gm.SelectedDeckPath;
            if (string.IsNullOrEmpty(path)) path = DeckSelection.ResolveDefault();
            if (string.IsNullOrEmpty(path))
            {
                error = "找不到可用卡组：请先在「编辑卡组」里保存一份卡组。";
                return false;
            }

            deck = DeckListLoader.Load(path);
            if (deck == null)
            {
                error = $"卡组文件无法读取：{path}";
                return false;
            }
            resolvedPath = path;
            return true;
        }

        // ==================== 失败 ====================

        private void Fail(string reason)
        {
            if (_stage == Stage.Failed || _stage == Stage.Idle) return;
            WebArenaOpening.OnSceneChange(false);
            _stage = Stage.Failed;
            LastError = reason;
            GD.PrintErr($"[LocalMatchLauncher] 本地对局启动失败：{reason}");

            var cb = _onImportFailed ?? _onFailed;
            _onImportFailed = null;
            _onFailed = null;

            // 【为什么要 _stopping 包一层】下面 `Dispose()` 会**同步**触发两条会话的 `OnDisconnected`，
            // 而 `OnlineArenaEntry` 也订阅了它，会在本方法中途回调进来 `StopIfRunning()` → `Stop()`。
            // 不加保护时两个收口会交织执行（`_seat1/_seat2` 边清边用），日志里表现为
            // "失败"与"已停止"交替出现。这里把清理段整体置于 `_stopping` 保护下，让重入直接返回。
            _stopping = true;
            try
            {
                DetachSeatEvents();
                try { _seat1?.Dispose(); } catch { /* 忽略 */ }
                try { _seat2?.Dispose(); } catch { /* 忽略 */ }
                _seat1 = null;
                _seat2 = null;
                _room1 = null;
                _room2 = null;
                _host?.Shutdown();
            }
            finally
            {
                _stopping = false;
            }

            if (_instance == this) _instance = null;
            if (GodotObject.IsInstanceValid(this)) QueueFree();

            // 【回调可能落在已经释放的节点上】`cb` 是调用方（MainMenu）的闭包，而失败往往发生在
            // 场景已经切走之后（本地对局启动成功进战场，随后才失败），此时 MainMenu 已被 `Free`，
            // 直接在回调里操作 UI 会抛 `ObjectDisposedException: 'MainMenu'`。
            // 回调本身无返回值、也无法在 `Action<string>` 上判断宿主有效性，因此这里只保证"不在
            // 已死节点上调用"由调用方自行守卫（见 `MainMenu.OnLocalMatchFailed`）。
            cb?.Invoke(reason);
        }

        private static string StageLabel(Stage stage) => stage switch
        {
            Stage.Connecting => "连接",
            Stage.CreatingRoom => "建房",
            Stage.JoiningRoom => "入房",
            Stage.WaitingDecks => "选择卡组",
            Stage.SubmittingDecks => "提交卡组",
            Stage.WaitingReady => "准备",
            Stage.StartingMatch => "开始对局",
            Stage.InMatch => "对局中",
            // 【重要】Idle/Failed 不能只说"未知"：房间页会把 StageName 直接展示给玩家
            Stage.Failed => "启动失败",
            Stage.Idle => "未启动",
            _ => "未知",
        };
    }
}
