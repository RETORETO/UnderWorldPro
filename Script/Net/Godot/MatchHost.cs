using System;
using System.Collections.Generic;
using Godot;
using Script.IO;
using Script.Manager;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【大厅/房间 · 批次 2】单场对局宿主（服务端侧）：把"一场对局"所需的全部服务端装配收进一个对象，
    /// 使**一个服务端进程可以同时托管多场对局**而互不干扰（每场一套 `GameInitializer` + 网关 + 座位↔会话绑定）。
    ///
    /// 职责（只做"托管"，不含房间规则）：
    ///  1. 装配：PM 调试命令依赖、`IntentHub`+`GodotIntentRouter`、`NetworkInputGateway`（按"座位→会话"下发决策请求），
    ///     并把网关注入 `TurnManager`/`CombatManager`；
    ///  2. 座位绑定：`BindSeat(seat, sessionId)` / `UnbindSession`（**绑定策略由上层决定**——本类不按连接顺序自己分配，
    ///     房间层（批次 3）按房间座位绑定；当前单场装配器 `NetworkMatchLauncher` 按连接顺序绑定）；
    ///  3. 消息路由：`HandleMessage(sessionId, envelopeType, payload)` 处理 `intent` / `choice_res`（含越权校验）；
    ///  4. 快照下行：`PushSnapshot()` 按座位逐玩家过滤（`SnapshotFilter.ForPlayer`）后定点下发；
    ///  5. 结束信号：订阅 `PlayerManager.OnGameOver` → `IsOver`/`WinnerSeat`（供房间层广播结果，批次 5 使用）。
    ///
    /// 多对局隔离的依赖（批次 2 已完成）：规则层不再依赖进程级单例——
    ///   · `EffectEngine` 取值改走 `CardManagerRef`（`EffectEngine.CM`）；
    ///   · 目标精筛的 PlayerManager 由 `CardManager.PlayerManagerRef` / `TurnManager` 显式传入 `TargetValidity`；
    ///   · 卡组可由 `GameInitializer.P1DeckOverride/P2DeckOverride` 显式指定，服务端不再读 UI 单例。
    ///   （`EffectEngine.Instance`/`CardManager.Instance`/`TurnManager.Instance` 仅作未注入时的兜底，生产路径不依赖。）
    /// </summary>
    public partial class MatchHost : IRoomMatchHost
    {
        /// <summary>本场对局标识（房间 id；单场装配器可用 "match_1"）。</summary>
        public string MatchId { get; }

        /// <summary>本场对局的服务端权威组合根（**本场独有**的一套 Manager）。</summary>
        public GameInitializer Game { get; private set; }

        /// <summary>服务端自省/测试：每次下发后给出完整快照（未过滤）。</summary>
        public Action<GameSnapshot> OnServerSnapshot;
        internal TrainingTrace Training;
        private void FinishTraining()
        {
            if (Training == null || !IsOver) return;
            try { Training.FinishIfWon(Game.TurnManager.FirstPlayerId, Game.PlayerManager.GetScoreTotal(1), Game.PlayerManager.GetScoreTotal(2)); }
            catch { Training.Cancel(); }
        }
        // Offline loopback can queue an owned, seat-filtered view in wire order.
        internal Action<string, GameSnapshot> LocalSeatSink { get; set; }
        internal event Action<int, PlayerIntent, bool> OnIntentJudged;
        internal event Action<int, ChoiceAck> OnChoiceJudged;
        internal Predicate<int> IncludeQuickResponseForecast { get; set; }

        private readonly INetTransport _transport;
        private IntentHub _hub;
        private NetworkInputGateway _gateway;

        // 座位(1/2) ↔ 会话（绑定策略由上层决定）
        private readonly Dictionary<int, string> _seatToSession = new Dictionary<int, string>();
        private readonly Dictionary<string, int> _sessionToSeat = new Dictionary<string, int>();

        /// <summary>
        /// 【B-2·2026-11-10】座位 → 快照下发流（记住"上一份**已发给该座位**的过滤后快照"的 uid→指纹，
        /// 用于把第二包起见面的全量改成 Zones 增量）。
        /// 座位重绑 / 解绑 / 停服时**必须** Reset：换了客户端就等于没有基准。
        /// </summary>
        private readonly Dictionary<int, SnapshotStreamState> _snapStreams = new Dictionary<int, SnapshotStreamState>();

        private bool _serving;
        private Action _onAsyncSettlementCompletedHandler;

        /// <summary>
        /// 行动、调度和选择共用房间时限。有挂起选择时只计等待作答的座位，双方可以并行。
        /// 由房间每秒驱动，处理回包时也检查，防止两个 Tick 之间的迟到操作逃过判负。
        /// </summary>
        private ActionClock _clock;

        /// <summary>优先权变更订阅（`StopServing` 要按同一委托退订）。</summary>
        private Action<int> _priorityHandler;

        /// <summary>
        /// 【行动权超时】本场行动时限（毫秒；≤0 = 用 `ActionClock` 默认 3 分钟）。
        /// 必须在 `StartServing()` **之前**设置 —— 时钟在接管网络侧时就创建并起表。
        /// </summary>
        public int ActionTimeoutMs { get; set; }

        /// <summary>计时器（测试/诊断只读）。</summary>
        public ActionClock Clock => _clock;

        /// <summary>
        /// 【时钟订阅】座位 → 订阅到期时刻（`Environment.TickCount64`）。
        ///
        /// 为什么不无条件每秒下发：实测**每秒两条额外的 `action_clock` 信封**会干扰同一进程里的
        /// 无 UI 驱动方（`SmartBotMatchTests` 的机器人因此不再出牌，全量回归红）。时钟的**唯一消费者**
        /// 是战场页那条进度条，所以改成"谁要画谁订阅"：战场页挂载期间每 2 秒续一次
        /// （<see cref="ClockSubTtlMs"/> 到期即停），机器人/测试裸会话永不订阅 ⇒ 零额外流量。
        /// 订阅本身**不是行动**，不得重置 3 分钟计时（否则刷订阅能逃避判负）。
        /// </summary>
        private readonly Dictionary<int, long> _clockSubs = new Dictionary<int, long>();
        private const int ClockSubTtlMs = 6000;

        /// <summary>某座位判负（房间层在"对局中**主动退出**"时调用）。
        /// **掉线已不再走这条路**：掉线改为保留座位等待重连，判负只由行动权 3 分钟超时触发。
        /// </summary>
        public void ForfeitSeat(int seat, string reason)
        {
            if (IsOver || (seat != 1 && seat != 2)) return;
            GD.Print($"[MatchHost] {MatchId} 座位 {seat} 判负（{reason}）");
            Training?.Cancel("forfeit");
            _clock?.ClearAll();
            Game?.PlayerManager?.Concede(seat);
            if (IsOver) PushSnapshot();
        }

        /// <summary>本场是否已结束（服务端权威）。</summary>
        public bool IsOver => Game?.PlayerManager?.IsGameOver == true;

        /// <summary>获胜座位（1/2；0=未结束或无胜者）。</summary>
        public int WinnerSeat { get; private set; }

        /// <summary>结束回调（座位号；房间层据此置 Finished 并广播结果）。</summary>
        public Action<int> OnGameOver { get; set; }

        public MatchHost(string matchId, GameInitializer game, INetTransport transport)
        {
            MatchId = string.IsNullOrEmpty(matchId) ? "match" : matchId;
            Game = game ?? throw new ArgumentNullException(nameof(game));
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>决策网关（测试/房间层观测用）。</summary>
        public NetworkInputGateway Gateway => _gateway;

        // ==================== 装配 ====================

        // StartServing already publishes the initial state.
        public void StartAndPublish() => StartServing();

        /// <summary>
        /// 接管本场对局的网络侧（幂等）。调用前 `Game` 应已完成 `InitializeAll()`（是否 `StartMatch()` 由上层决定）。
        /// </summary>
        public void StartServing()
        {
            if (_serving) return;
            _serving = true;

            var pm = Game.PMCommandManager;
            if (pm != null) ConfigureServerPMCommands(pm);

            var router = new GodotIntentRouter(Game.PlayerActionService, Game.CardManager, pm);
            _hub = new IntentHub(router);
            // 决策下行和重发按座位寻址，计时从首次等待开始（含离线座位）。
            _gateway = new NetworkInputGateway(_transport, SessionOfSeat, IsSeatConnected,
                publishStateBeforeChoice: PushSnapshot,
                projectChoice: (request, seat) => SnapshotFilter.ProjectChoiceTargets(request, seat, Game.CardManager))
            {
                Replaying = _replaying,
                Timeline = _timeline,
                Sequence = _choiceSequence,
                ChoiceOpened = OnChoiceOpened,
                ChoiceAnswered = OnChoiceAnswered,
                AckIssued = (seat, ack) => { Training?.Ack(seat, ack.RequestId, ack.Ok); OnChoiceJudged?.Invoke(seat, ack); },
                CheckDeadline = () => CheckTimeout(Now()),
            };

            if (_resumeGateway != null)
            {
                _resumeGateway.ResumeFromReplay(_gateway);
                _gateway = _resumeGateway;
                _resumeGateway = null;
            }
            Game.TurnManager.InputGateway = _gateway;
            Game.CombatManager.InputGateway = _gateway;
            // 【P0·联机决策接线修复】**必须同时注入 `EffectEngine`**：效果层的大量"玩家选择"
            // （检索牌库 / 弃牌 / 封印取手牌 / 检视 / 可选支付 / 预测 X …）走的是**引擎自己的**
            // `EffectEngine.InputGateway` 分支（`ExecuteVerbAsync` 等）。此前只注入了 TurnManager/CombatManager，
            // 引擎侧永远为 null ⇒ 联机时那些效果全部落到"服务端无 UI"的**确定性兜底**
            // （检索取第一张、弃牌弃第一张…），玩家根本没得选。
            // 唯一会注入引擎的 `GameInitializer.SetInputGateway` 在生产路径上从未被调用（只在测试里用），故在此补齐。
            if (Game.EffectEngine != null) Game.EffectEngine.InputGateway = _gateway;

            // 异步决策续算完成后主动广播快照（避免客户端完成选择后 UI 无反馈）
            _onAsyncSettlementCompletedHandler = RequestSnapshot;
            Game.TurnManager.OnAsyncRevealDenied += SendRevealDenial;
            Game.TurnManager.OnAsyncSettlementCompleted += _onAsyncSettlementCompletedHandler;

            // 【联机开局·第0回合调度步骤】**此处不再触发调度**：
            // 调度请求是"座位→会话"解析后的首个决策请求，若在这里下发，客户端往往还没收到
            // `room.Phase=InMatch`（＝进入对局的就绪信号）并挂载战场页，请求会被漏接（表现为不弹窗）。
            // 按方案 B：调度改由房间层在**房间广播之后**调用 `StartMulligan()` 触发。
            // 这里只推一份初始快照，让客户端进入对局界面即可看到起手手牌。

            // 结束信号（房间层据此宣布结果；批次 5 会在此广播 RoomState(Finished)）
            if (Game.PlayerManager != null)
                Game.PlayerManager.OnGameOver += OnPlayerManagerGameOver;

            // 【行动权超时 · 2026-11-05】建局即起表：建局时优先权可能已经确立（`PriorityPlayerId=1/2`），
            // 不为此起表的话"先手玩家挂机"永远不会被判负。之后的每次转移由 `OnPriorityChanged` 接管。
            if (_replaying) return;
            _clock = new ActionClock(ActionTimeoutMs > 0 ? ActionTimeoutMs : ActionClock.DefaultTimeoutMs);
            if (Game.TurnManager != null)
            {
                _priorityHandler = OnPriorityChanged;
                Game.TurnManager.OnPriorityChanged += _priorityHandler;
                int priority = Game.TurnManager.PriorityPlayerId;
                if (priority == 1 || priority == 2) _clock.Reset(priority, Now());
            }

            if (_gateway.PendingCount() != 0)
            {
                _clock.ClearAll();
                for (int seat = 1; seat <= 2; seat++)
                    if (_gateway.PendingCount(seat) > 0) _clock.Reset(seat, Now());
            }
            PushSnapshot();
            GD.Print($"[MatchHost] {MatchId} 已接管网络侧（座位绑定数 {_seatToSession.Count}）");
        }

        /// <summary>
        /// 【第0回合·调度步骤】联机开局的正式触发点：由**房间层**在 `room.Phase=InMatch` 广播**之后**调用。
        /// 只负责把阶段置为第 0 回合并下发一份快照（客户端据此弹调度框）；
        /// **不主动下发决策请求**——客户端收到 InMatch 是延迟一帧才挂载战场页的，
        /// 服务端若此刻发请求会落在"尚未订阅决策请求"的空档里而丢失。
        /// 之后只等客户端主动上报（`PlayerIntent.MulliganReport`），双方齐了自动结算并开始第一回合。
        /// 幂等：`TurnManager.BeginMulligan` 内部已做重复保护；网关未注入时直接开始第一回合。
        /// </summary>
        private bool _startingMulligan;

        public async void StartMulligan()
        {
            if (!_serving || Game?.TurnManager == null || _startingMulligan || IsOver) return;
            _startingMulligan = true;
            try
            {
                await Game.DealOpeningHandsAsync();
            }
            catch (Exception ex)
            {
                GD.PushError($"[MatchHost] {MatchId} 发放起始手牌失败：{ex}");
                return;
            }
            if (!_serving || !GodotObject.IsInstanceValid(Game) || IsOver) return;
            GD.Print($"[MatchHost] {MatchId} 进入第0回合·调度步骤（等客户端上报调度选择）");

            // 【行动权超时】第0回合没有行动权（`PriorityPlayerId == 0`），所以**双方各自 3 分钟**：
            // 谁上报调度谁停表（`HandleMessage` 的 `MulliganReport` 分支），没上报的一方继续走满 3 分钟判负。
            _clock?.ClearAll();
            long now = Now();
            _clock?.Reset(1, now);
            _clock?.Reset(2, now);

            using var batch = new PublicationBatch(this);
            Game.TurnManager.BeginMulligan();
            RequestSnapshot();   // 让客户端立刻看到「第0回合 / 调度步骤」并弹出调度框
        }

        /// <summary>释放本场托管（房间销毁/重开时调用）：退订并解除网关注入，避免事件残留造成跨局串扰。</summary>
        public void StopServing()
        {
            if (!_serving) return;
            FinishTraining();
            Training?.Cancel();
            DetachGame();
            _clockSubs.Clear();
            _seatToSession.Clear();
            _sessionToSeat.Clear();
            _snapStreams.Clear();
            _steps.Clear();
            _window.Reset();
            _undoRequestedBy = 0;
            _consented = false;
            GD.Print($"[MatchHost] {MatchId} 已停止托管");
        }

        private void DetachGame()
        {
            _serving = false;
            _publicationPending = false;
            _gateway?.Close();

            if (Game?.TurnManager != null) Game.TurnManager.OnAsyncRevealDenied -= SendRevealDenial;
            if (_onAsyncSettlementCompletedHandler != null && Game?.TurnManager != null)
                Game.TurnManager.OnAsyncSettlementCompleted -= _onAsyncSettlementCompletedHandler;
            _onAsyncSettlementCompletedHandler = null;

            if (_priorityHandler != null && Game?.TurnManager != null)
                Game.TurnManager.OnPriorityChanged -= _priorityHandler;
            _priorityHandler = null;
            _clock?.ClearAll();
            _clock = null;

            if (Game?.PlayerManager != null)
                Game.PlayerManager.OnGameOver -= OnPlayerManagerGameOver;

            if (Game?.TurnManager != null) Game.TurnManager.InputGateway = null;
            if (Game?.CombatManager != null) Game.CombatManager.InputGateway = null;
            // 与 StartServing 对称：解除引擎侧网关注入（避免跨局串扰 / 悬挂网关）
            if (Game?.EffectEngine != null) Game.EffectEngine.InputGateway = null;
        }

        private void OnPlayerManagerGameOver(int winnerId)
        {
            _gateway?.Close();
            Game.TurnManager.RecordPublicGameOver(winnerId);
            _clock?.ClearAll();   // 对局结束：不再有人需要被计时
            WinnerSeat = winnerId;
            Training?.Winner(winnerId);
            GD.Print($"[MatchHost] {MatchId} 对局结束：获胜座位 {winnerId}");
            OnGameOver?.Invoke(winnerId);
            if (_batchDepth == 0) FinishTraining();
        }

        // ==================== 行动与决策共用时限 ====================

        private void OnPriorityChanged(int seat)
        {
            if (_clock == null || IsOver || _gateway.PendingCount() != 0) return;
            _clock.ClearAll();
            _clock.Reset(seat, Now()); // 过渡阶段 seat=0 时不开表
        }

        private void OnChoiceOpened(int seat)
        {
            if (_clock == null || IsOver) return;
            // 第一条选择取代先前的优先权窗口。并发询问另一方、同席排队均不续已有的表。
            if (_gateway.PendingCount() == 1) _clock.ClearAll();
            if (!_clock.IsTiming(seat)) _clock.Reset(seat, Now());
        }

        private void OnChoiceAnswered(int seat)
        {
            if (_clock == null || IsOver) return;
            // 网关已核对请求和座位，主动取消同样是合法回答。优先在 await 续算前停表，
            // 让续算中的新问题或优先权切换自行起表，避免在返回外层时误覆盖。
            if (_gateway.PendingCount(seat) != 0)
                _clock.Reset(seat, Now());
            else
                _clock.ClearSeat(seat);
            if (_gateway.PendingCount() == 0)
                OnPriorityChanged(Game.TurnManager.PriorityPlayerId);
        }

        private void CheckTimeout(long nowMs)
        {
            if (_clock == null || IsOver) return;
            int loser = _clock.CheckExpired(nowMs);
            if (loser == 0) return;
            ForfeitSeat(loser, _gateway.PendingCount(loser) > 0 ? "选择超时" : "超时未行动");
        }

        public void Tick(long nowMs)
        {
            if (_clock == null) return;
            CheckTimeout(nowMs);
            if (!IsOver) PublishActionWindowIfReopened();

            // 秒级时钟下发（驱动客户端进度条）。判负后 `_clock` 已被清空，剩余量变 -1 → 客户端自行隐藏。
            // 只发给**订阅过**的座位（`Kind.ClockSync`）：没有 UI 的驱动方（机器人/测试裸会话）一条也收不到。
            PushClock(nowMs);
        }

        /// <summary>
        /// 【行动权计时】把"谁还剩多少毫秒"每秒下发给两个座位。
        /// 只发 4 个整数，不重发整局快照 —— 倒计时是时间驱动的，塞进快照会让"每秒一份全量快照"成为常态。
        /// </summary>
        private void PushClock(long nowMs)
        {
            if (_clock == null || _transport == null) return;

            int priority = Game?.TurnManager?.PriorityPlayerId ?? 0;
            int r1 = _clock.RemainingMs(1, nowMs);
            int r2 = _clock.RemainingMs(2, nowMs);
            // 计时条显示实际作答方；同时选择时和调度一样，双方各看自己的剩余时间。
            if (_gateway.PendingCount() != 0)
                priority = r1 >= 0 && r2 >= 0 ? 0 : r1 >= 0 ? 1 : 2;
            if (priority == 0 && r1 < 0 && r2 < 0) return;   // 阶段过渡窗口：没有任何人在计时，不发

            var snap = new ActionClockSnap
            {
                PrioritySeat = priority,
                Seat1RemainingMs = r1,
                Seat2RemainingMs = r2,
                TotalMs = _clock.TimeoutMs,
            };
            string enveloped = NetEnvelope.Wrap(NetEnvelope.Types.ActionClock, ActionClockCodec.Serialize(snap));
            for (int seat = 1; seat <= 2; seat++)
            {
                if (!IsClockSubscribed(seat, nowMs)) continue;   // 没人画进度条就不发（见 `_clockSubs`）
                string sid = SessionOfSeat(seat);
                if (string.IsNullOrEmpty(sid) || !_transport.IsSessionConnected(sid)) continue;
                _transport.SendToSession(sid, enveloped);
            }
        }

        /// <summary>该座位的时钟订阅是否还在有效期内（过期条目顺手清掉）。</summary>
        private bool IsClockSubscribed(int seat, long nowMs)
        {
            if (!_clockSubs.TryGetValue(seat, out long until)) return false;
            if (until < nowMs) { _clockSubs.Remove(seat); return false; }
            return true;
        }

        private static PlayerIntent ReadIntent(string payload)
        {
            try { return IntentSerializer.DeserializeIntent(NetEnvelope.UnwrapPayload(payload)); }
            catch { return null; } // 原始请求交给 IntentHub 生成失败回执
        }

        /// <summary>【掉线重连】把挂起中的决策请求重发给该座位（掉线期间下发失败的那些）。</summary>
        public void ResendPendingChoices(int seat) => _gateway?.ResendPendingToSeat(seat);

        // 与 LobbyServer.Tick 一致的单调时间源。回归测试可注入相同的虚拟时基。
        internal Func<long> Now { get; set; } = () => System.Environment.TickCount64;

        // ==================== 座位绑定 ====================

        /// <summary>把座位绑定到会话（重复绑定同座位会覆盖，旧会话解绑）。</summary>
        public void BindSeat(int seat, string sessionId)
        {
            if (seat != 1 && seat != 2) throw new ArgumentOutOfRangeException(nameof(seat), "座位只能是 1 或 2");
            if (string.IsNullOrEmpty(sessionId)) return;

            if (_seatToSession.TryGetValue(seat, out var old) && old != sessionId) _sessionToSeat.Remove(old);
            _seatToSession[seat] = sessionId;
            _sessionToSeat[sessionId] = seat;
            // 【B-2】换/绑客户端 ⇒ 该座位没有可对齐的基准，下一包必须是全量
            SetHistoryDelta(seat, false);
            GD.Print($"[MatchHost] {MatchId} 绑定：会话 {sessionId} → 座位 {seat}");
        }

        /// <summary>按会话解绑（掉线/离开）。</summary>
        public void UnbindSession(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            if (!_sessionToSeat.TryGetValue(sessionId, out var seat)) return;
            _sessionToSeat.Remove(sessionId);
            _seatToSession.Remove(seat);
            // 【B-2】掉线解绑：基准作废（重连会走 `PushSnapshotToSeat` 的全量补发）
            SnapshotStreamOf(seat).Reset();
            GD.Print($"[MatchHost] {MatchId} 解绑：会话 {sessionId}（座位 {seat}）");
        }

        /// <summary>座位 → 会话（未绑定返回 null）。</summary>
        public string SessionOfSeat(int seat) => _seatToSession.TryGetValue(seat, out var s) ? s : null;

        /// <summary>会话 → 座位（未绑定返回 0）。</summary>
        public int SeatOfSession(string sessionId)
            => !string.IsNullOrEmpty(sessionId) && _sessionToSeat.TryGetValue(sessionId, out var seat) ? seat : 0;

        /// <summary>座位是否已绑定且连接在线。</summary>
        public bool IsSeatConnected(int seat)
        {
            string sid = SessionOfSeat(seat);
            return !string.IsNullOrEmpty(sid) && _transport.IsSessionConnected(sid);
        }

        // ==================== 消息路由 ====================

        /// <summary>
        /// 处理一条属于本场的对局通道消息。返回 true 表示已处理（上层不应再回"不在对局中"）。
        /// 未绑定座位的会话（越权/旁观）一律拒绝并回执。
        /// </summary>
        public bool HandleMessage(string sessionId, string envelopeType, string payload)
        {
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using var messageAudit = new FrameAuditSpan("audit.message");
#endif
            if (!_serving) return false;
            int seatOfSender = SeatOfSession(sessionId);
            if (envelopeType == NetEnvelope.Types.ChoiceResult)
            {
                if (seatOfSender == 0)
                {
                    GD.PrintErr($"[MatchHost] {MatchId} 拒绝未绑定会话 {sessionId} 的决策回包");
                    return true;
                }
                // 网关在接收前检查时限，已结束/迟到的请求只回 stale，绝不唤醒结算。
                return TryHandleChoiceResult(payload, seatOfSender) || IsOver;
            }

            if (envelopeType != NetEnvelope.Types.Intent) return false;
            long now = Now();
            CheckTimeout(now);
            if (IsOver) return true;

            var intent = ReadIntent(payload);
            if (seatOfSender != 0 && intent?.IntentKind == PlayerIntent.Kind.ClockSync)
            {
                _clockSubs[seatOfSender] = now + ClockSubTtlMs;
                return true;
            }

            int seat = seatOfSender;
            if (seat == 0)
            {
                // 越权：该会话未绑定本场座位（不应能对本场发意图）
                var denied = IntentSerializer.SerializeResult(new IntentResult
                {
                    IntentId = null, Success = false,
                    Error = $"越权：会话 {sessionId} 未绑定本场（{MatchId}）的任何座位",
                });
                _transport.SendToSession(sessionId, NetEnvelope.Wrap(NetEnvelope.Types.IntentResult, denied));
                GD.PrintErr($"[MatchHost] {MatchId} 拒绝未绑定会话 {sessionId} 的意图");
                return true;
            }

            if (HandleTimelineIntent(sessionId, seat, intent)) return true;
            Training?.Intent(seat, intent);
            var checkpoint = CaptureCheckpoint(intent);
            bool mulligan = Game.TurnManager.IsMulliganPhase;
            using var batch = new PublicationBatch(this);
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("rules.intent");
            var resultJson = BlockedPm(intent)
                ? IntentSerializer.SerializeResult(new IntentResult
                {
                    IntentId = intent.IntentId, Success = false, Error = "双方同意开启撤销模式后才能使用 PM 命令。"
                })
                : _hub.HandleIntent(sessionId, seat, payload);
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("rules.intent.done");
            bool success = IntentSerializer.DeserializeResult(resultJson)?.Success == true;
            if (success && checkpoint.HasValue && CompareState(intent) && checkpoint == BattlePoint.Read(Game))
                checkpoint = null;
            if (success && !IsOver && intent != null && RebuildGame != null)
                Remember(new BattleStep { Seat = seat, Action = intent, Before = checkpoint });
            OnIntentJudged?.Invoke(seat, intent, success);
            if (intent != null) Training?.Ack(seat, intent.IntentId, success);
            // 等待选择时，其他意图不能为正在作答的座位续时。调度也只认当前阶段有效的上报。
            if (!IsOver && _clock != null && _gateway.PendingCount() == 0 && _clock.IsTiming(seat)
                && intent != null && success)
            {
                if (mulligan)
                {
                    if (Game.TurnManager.IsMulliganPhase && intent.IntentKind == PlayerIntent.Kind.MulliganReport)
                        _clock.ClearSeat(seat);
                }
                else if (intent.IntentKind is not (PlayerIntent.Kind.MulliganReport or PlayerIntent.Kind.InspectByHover))
                    _clock.MarkAction(seat, Now());
            }
            _transport.SendToSession(sessionId, NetEnvelope.Wrap(NetEnvelope.Types.IntentResult, resultJson));

            // 权威结算后广播最新整局快照（各玩家按可见性过滤）
            RequestSnapshot();
            return true;
        }

        /// <summary>把一条握手层已解包的决策回包交给网关（上层也可直接调 `HandleMessage`）。</summary>
        public bool TryHandleChoiceResult(string payload, int seat = 0)
        {
            using var batch = new PublicationBatch(this);
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("rules.choice");
            var answer = ChoiceSerializer.DeserializeResult(NetEnvelope.UnwrapPayload(payload));
            var request = _gateway?.FindPending(answer?.RequestId, seat);
            if (Training?.Active(seat) == true && request != null)
                try { Training.Choice(seat, SnapshotFilter.ProjectChoiceTargets(request, seat, Game.CardManager), answer); }
                catch { Training.Cancel(); }
            var before = ChoicePoint(request);
            bool handled = _gateway != null && _gateway.TryHandleResult(payload, seat);
            if (handled && !IsOver && RebuildGame != null && _gateway.LastAck?.Ok == true)
            {

                // 同一段前缀跨几次回退，重放时请求序号仍然连续。
                if (_timeline > 0) answer.RequestId = answer.RequestId[($"t{_timeline}_").Length..];
                Remember(new BattleStep { Seat = seat, Reply = answer, Before = before });
            }
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("rules.choice.done");
            if (handled && _transport is LocalMatchTransport local) local.OnChoiceProcessed();
            if (handled && !IsOver) PublishActionWindowIfReopened();
            return handled;
        }

        // ==================== 快照下行 ====================

        public void SetHistoryDelta(int seat, bool enabled)
        {
            var stream = SnapshotStreamOf(seat);
            stream.Reset();
            stream.EnableHistoryDelta = enabled;
        }

        // Collapse synchronous settlement notifications only within ONE command.
        // Pre-choice pushes remain immediate. Never span an await or the next command:
        // consecutive activations in one frame may each create a visible stack entry.
        private int _batchDepth;
        private bool _publicationPending;

        private readonly struct PublicationBatch : IDisposable
        {
            private readonly MatchHost _host;
#if GODOT_WEB
            private readonly ulong _started;
#endif

            public PublicationBatch(MatchHost host)
            {
                _host = host;
                host._batchDepth++;
#if GODOT_WEB
                _started = Time.GetTicksUsec();
#endif
            }

            public void Dispose()
            {
                if (--_host._batchDepth != 0) return;
                _host.FinishTraining();
                if (!_host._publicationPending) return;
                if (_host._transport is LocalMatchTransport local)
                {
                    bool spent = false;
#if GODOT_WEB
                    spent = !_host.IsOver && MatchFrameBudget.YieldBeforeProjection(Time.GetTicksUsec() - _started);
#endif
                    if ((spent || local.HasPublishedInPoll) &&
                        local.DeferTrailingPublication(_host.FlushPendingPublication, spent))
                    {
                        if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("rules.yield");
                        return;
                    }
                }
                _host.PushSnapshot();
            }
        }

        private void FlushPendingPublication()
        {
            // An explicit publication or StopServing may have superseded this request.
            if (_serving && _publicationPending) PushSnapshot();
        }

        private void RequestSnapshot()
        {
            if (_batchDepth == 0) PushSnapshot();
            else _publicationPending = true;
        }

        private bool _publishedActionWindowLocked;

        private void PublishActionWindowIfReopened()
        {
            // 回包续算可能先发布结算结果，再由外层 finally 释放原子锁。
            if (_publishedActionWindowLocked && Game?.TurnManager?.IsAtomicLocked == false)
                RequestSnapshot();
        }

        /// <summary>向本场两个座位逐玩家过滤后下发当前快照；无座位绑定时只回调服务端自省。</summary>
        private GameSnapshot PublicationSource() =>
            _transport is LocalMatchTransport && OnServerSnapshot == null
                ? Game?.BuildPlayerProjectionSource() : Game?.BuildSnapshot();

        public void PushSnapshot()
        {
            if (_replaying) return;
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.build");
            // 本地传输只入队，整次同步发布内规则状态不变。回调和远程传输保持独立。
            using var publication = _transport is LocalMatchTransport && OnServerSnapshot == null
                ? Game?.TurnManager?.EffectEngineRef?.BeginLegalityProjection() : null;
            var snap = PublicationSource();
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.built");
            if (snap == null)
            {
                GD.Print("[MatchHost] BuildSnapshot 返回 null（未下行）");
                return;
            }
            Publish(snap, _transport is LocalMatchTransport && OnServerSnapshot == null);
        }

        /// <summary>用给定快照下发（避免重复 Build；房间/测试可复用）。</summary>
        public void PushSnapshot(GameSnapshot snap) => Publish(snap, false);

        private void Publish(GameSnapshot snap, bool fresh)
        {
            if (snap == null) return;
            StampTimeline(snap);
            _publicationPending = false;
            _publishedActionWindowLocked = snap.ActionWindowLocked;

            int handCount = 0;
            foreach (var z in snap.Zones) if (z.Zone == Script.Enums.CardZone.Hand) handCount++;
            GD.Print($"[MatchHost] {MatchId} 下行快照 总卡数={snap.Zones.Count} 手牌数={handCount}（按玩家过滤）");

            // Local sends only enqueue owned copies. The two viewers can share
            // read-only rule scans until the next callback or authoritative action.
            using (_transport is LocalMatchTransport && OnServerSnapshot == null
                ? Game?.TurnManager?.EffectEngineRef?.JoinReadOnlyProjection() : null)
            {
                for (int seat = 1; seat <= 2; seat++)
                {
                    string sid = SessionOfSeat(seat);
                    if (string.IsNullOrEmpty(sid) || !_transport.IsSessionConnected(sid)) continue;
                    if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.legality", WebSafeText.Int(seat));
                    var legality = BuildLegalityView(seat);
                    if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.filter");
                    SendSnapshotToSeat(seat, sid, snap, legality, fresh);
                    if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.sent");
                }
            }

            OnServerSnapshot?.Invoke(snap);
        }

        /// <summary>
        /// 【B-2·2026-11-10】按座位流状态决定"发全量还是发增量"，并投递。
        /// 全量/增量的判定与报文生成都在 `SnapshotStreamState` 里（一处实现，`MatchHost` 与
        /// `NetworkMatchLauncher` 的兜底下发路径共用），本方法只负责投递与日志。
        /// </summary>
        private void SendSnapshotToSeat(int seat, string sid, GameSnapshot snap, GameViewSnap legality, bool fresh = false)
        {
            if (Training?.Active(seat) == true)
                try { Training.View(seat, SnapshotFilter.ForPlayer(snap, seat, legality)); }
                catch { Training.Cancel(); }
            if (_transport is LoopbackTransport && LocalSeatSink != null)
            {
                LocalSeatSink(sid, SnapshotFilter.ForLocalPlayer(snap, seat, legality));
                return;
            }
            if (_transport is LocalMatchTransport local && local.TrySendPlayerSnapshot(sid, snap, seat, legality, fresh))
            {
                if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.dispatch");
                return;
            }
            var view = SnapshotFilter.ForPlayer(snap, seat, legality);
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("snapshot.dispatch");
            var stream = SnapshotStreamOf(seat);
            string wire = stream.BuildWire(view);
            if (wire == null) return;
            _transport.SendToSession(sid, wire);
            GD.Print($"[MatchHost] {MatchId} 座位{seat} 下发{(stream.LastWasDelta ? "增量" : "全量")}"
                     + $" 报文长={Script.IO.WebSafeText.Int(stream.LastWireLength)}"
                     + $" 增={Script.IO.WebSafeText.Int(stream.LastAddedCount)}"
                     + $" 变={Script.IO.WebSafeText.Int(stream.LastChangedCount)}"
                     + $" 基准={Script.IO.WebSafeText.Int(stream.Seq)}");
        }

        /// <summary>座位 → 快照下发流（全量/增量基准）。首次访问自动创建。</summary>
        private void SendRevealDenial(int seat, string reason)
        {
            var session = SessionOfSeat(seat);
            if (!_serving || string.IsNullOrEmpty(session) || string.IsNullOrEmpty(reason)) return;
            // 此时原意图已经受理，不关联其它待确认的本地动作。
            var payload = IntentSerializer.SerializeResult(new IntentResult { Success = false, Error = reason });
            _transport.SendToSession(session, NetEnvelope.Wrap(NetEnvelope.Types.IntentResult, payload));
        }

        private SnapshotStreamState SnapshotStreamOf(int seat)
        {
            if (!_snapStreams.TryGetValue(seat, out var s))
            {
                s = new SnapshotStreamState();
                _snapStreams[seat] = s;
            }
            return s;
        }

        /// <summary>【P2·合法性投影】为某座位生成"可发动/合法目标"投影（服务端算，客户端只读）。</summary>
        private GameViewSnap BuildLegalityView(int seat)
            => Game == null
                ? null
                : Script.Manager.LegalityProjection.Build(Game.CardManager, Game.PlayerManager, Game.TurnManager,
                    Game.ZoneManager, seat, Game.PlayerActionService, IncludeQuickResponseForecast?.Invoke(seat) != false);

        /// <summary>
        /// 只向某座位下发（该座位掉线/未绑定时静默跳过）。
        ///
        /// 🔴 【B-2】这条路径是**重连补发**，客户端是从零重建的 ⇒ 必须先 `Reset()` 座位流，
        /// 保证这一包一定是**全量**。否则会把增量发给一个没有基准的客户端（被拒收，战场一片空白）。
        /// </summary>
        public void PushSnapshotToSeat(int seat)
        {
            string sid = SessionOfSeat(seat);
            if (string.IsNullOrEmpty(sid) || !_transport.IsSessionConnected(sid)) return;
            var snap = seat > 0 ? PublicationSource() : Game?.BuildSnapshot();
            if (snap == null) return;
            StampTimeline(snap);
            var legality = BuildLegalityView(seat);
            SnapshotStreamOf(seat).Reset();
            SendSnapshotToSeat(seat, sid, snap, legality);
            OnServerSnapshot?.Invoke(snap);
        }

        // ==================== PM 调试命令（服务端无 Arena 场景时用） ====================

        private void ConfigureServerPMCommands(PMCommandManager pm)
        {
            pm.Initialize(
                Game.CardManager,
                Game.DeckManager,
                () => Game.AreaManager?.GetOrderedAreaUids() ?? new List<string>(),
                (pid, count) => Game.PlayerActionService?.DrawCards(pid, count),
                Game.ZoneManager,
                onZoneChanged: null,
                refreshCardUI: null,
                getFaceUp: null,
                setFaceUp: null,
                // 【2026-10】联机服务端**没有本机窗口**：`investigation`/`battle` 改为经决策协议
                // 把对抗窗口下发给玩家（见 PMCommandManager.ExecuteInvestigation/ExecuteStrength →
                // CombatManager.ResolveCombatFromDebug → ResolveStrengthDamageAsync/...PlacementAsync）。
                openCombatWindow: null,
                areaManager: Game.AreaManager,
                drawAndAddNewArea: () => DrawAndAddAreaForDebug(),
                stackManager: Game.StackManager);
            // 对抗命令的结算入口（显式注入，避免依赖 GameInitializer 装配顺序）
            pm.CombatManagerRef = Game.CombatManager;
            // 【2026-10-31】`replacearea` 需要地区卡组（按编号取卡 + 旧地区放回卡组）
            pm.WorldDeckRef = Game.WorldDeckManager;
        }

        /// <summary>PM 命令 addarea 的纯逻辑实现：从世界牌库抽 1 张地区卡注册为新区（不建 UI），作用于**本场**。</summary>
        private bool DrawAndAddAreaForDebug()
        {
            var svc = Game?.PlayerActionService;
            if (svc == null || Game.AreaManager == null) return false;
            var initial = svc.DrawInitialAreas(1);
            if (initial == null || initial.Count == 0) return false;
            var area = initial[0];
            int index = Game.AreaManager.GetOrderedAreaUids().Count + 1;
            svc.RegisterArea(area.UID, index, area);
            return true;
        }
    }
}
