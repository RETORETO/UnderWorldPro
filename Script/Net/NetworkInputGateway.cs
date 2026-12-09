using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Script.Net
{
    /// <summary>
    /// 【C/S 化 P2 / 批次 1 会话化】网络输入网关：服务端权威模式下，把"需玩家决策"变为"经网络下发请求→等回包续算"。
    ///
    /// 与 AutoInputGateway（测试预设）互补（原 LocalInputGateway 已于 2026-10-27 作为死代码删除）：
    /// - 本网关把 ChoiceRequest 序列化为 JSON，经 INetTransport **按会话**下发（座位由注入的 `seatToSession` 解析）；
    /// - 由传输统一分发方（`ServerHost` / `NetworkMatchLauncher`）把上行的 ChoiceResult 交给 `TryHandleResult`，
    ///   按 `RequestId` 完成对应的 TaskCompletionSource；
    /// - EffectEngine/TurnManager 的 *Async 路径 await 此结果，实现"挂起→等网络→续算"。
    ///
    /// 这是 MTGA 类"服务端 await 客户端响应"状态机的核心闭环。
    /// </summary>
    public class NetworkInputGateway : IInputGateway
    {
        private readonly INetTransport _transport;
        /// <summary>
        /// 座位（=对局内 playerId 1/2）→ 会话 id 的解析器：对局层把 Seat↔Session 绑定后注入。
        /// 默认按**回环约定** `"p" + seat`（`LoopbackTransport` 测试用）；真实传输必须显式传入（见 `NetworkMatchLauncher`）。
        /// </summary>
        private readonly Func<int, string> _seatToSession;

        /// <summary>
        /// 【掉线重连 · 2026-11-05】座位 → 该座位当前是否**在线**。
        /// 为 null 时一律视为在线（回环/单测的旧行为不变）。
        /// 有了它，网关才能在"玩家掉了但服务端正在等他选牌"时选择**挂起等重连**而不是替他取消。
        /// </summary>
        private readonly Func<int, bool> _seatOnline;
        private readonly Action _publishStateBeforeChoice;
        private readonly Func<ChoiceRequest, int, ChoiceRequest> _projectChoice;
        /// <summary>挂起中的请求：完成源 + 该请求应回答的座位（M4：防止对手代答/取消本方决策）。</summary>
        private sealed class Pending
        {
            public TaskCompletionSource<ChoiceResult> Tcs;
            /// <summary>请求下发给哪个座位（= 对局内 playerId）。</summary>
            public int Seat;
            /// <summary>
            /// 【掉线重连 · 2026-11-05】原始请求体 —— 重连后要靠它**原样重发**。
            /// 只留 RequestId 是不够的：`ChoiceRequest` 里带着窗口形态、候选卡、SelectCount 等全部上下文，
            /// 重建一份必然与当时不一致（客户端弹出来的窗会和掉落前的那个不是同一个）。
            /// </summary>
            public ChoiceRequest Req;
            /// <summary>上次下发到的会话（诊断用；重连后会被新会话覆盖）。</summary>
            public string LastSessionId;
            /// <summary>本次挂起期间是否已经为"掉线"延长过一次超时（防止无限延长）。</summary>
            public bool OfflineExtended;
            /// <summary>超时定时器（重发/延长时要先停掉旧的，否则会有两个定时器竞争同一个请求）。</summary>
            public System.Timers.Timer Timer;
        }

        /// <summary>
        /// 【掉线重连】目标座位掉线时，决策请求最多额外等多久（毫秒）。
        /// 与行动权时限（3 分钟）对齐：掉线玩家要么在这段时间内回来接着选，要么由行动权计时判负结束对局。
        /// 刻意不引用 `Script.Net.Lobby.ActionClock` 的常量 —— 网关属于对局通道，不该反向认识大厅层。
        /// </summary>
        public const int OfflineGraceMs = 3 * 60 * 1000;
        internal int OfflineGraceSeconds { get; set; } = OfflineGraceMs / 1000;

        // 挂起的请求：key = 请求唯一 id，value = 完成源。收到回包按 CorrelationId 匹配。
        // 真实网络下 OnClientMessage 可能在传输回调线程触发，故用 lock 保护字典（P3 并发安全）。
        private readonly Dictionary<string, Pending> _pending =
            new Dictionary<string, Pending>();
        private readonly object _lock = new object();
        private int _seq;

        public NetworkInputGateway(INetTransport transport, Func<int, string> seatToSession = null,
                                   Func<int, bool> seatOnline = null, Action publishStateBeforeChoice = null,
                                   Func<ChoiceRequest, int, ChoiceRequest> projectChoice = null)
        {
            _transport = transport;
            _seatToSession = seatToSession ?? (seat => "p" + seat);
            _seatOnline = seatOnline;
            _publishStateBeforeChoice = publishStateBeforeChoice;
            _projectChoice = projectChoice;
            // 注意：不在此处订阅会话消息 —— 传输层为单委托（见 INetTransport 实现），
            // 若在此订阅会被后续同传输的其它订阅者覆盖。改由传输统一分发方（`ServerHost` 或 `NetworkMatchLauncher`）
            // 显式调用 TryHandleResult 转发 ChoiceResult，避免订阅被覆盖导致网关永远等不到回包。
        }

        /// <summary>
        /// 供传输统一分发方（服务端 OnServerMessage）把客户端上行的消息转发给网关：
        /// 若消息是 ChoiceResult（correlation 匹配到挂起请求）则完成对应等待并返回 true；否则返回 false。
        /// 兼容两种输入：信封格式（`V2:choice_res|...`）与旧裸 JSON（未包裹）。
        ///
        /// 【M4】`seat` = 提交回包的会话所绑定的座位（0/false 表示调用方无法提供或不做校验，保持旧行为）：
        /// 与请求下发目标座位不一致时**不完成等待**（并保留挂起状态等真正的玩家回答），只记一条拒绝日志。
        /// </summary>
        public bool TryHandleResult(string json, int seat = 0)
        {
            var payload = NetEnvelope.UnwrapPayload(json);   // 信封则解包，否则原样
            var result = ChoiceSerializer.DeserializeResult(payload);
            if (result == null || string.IsNullOrEmpty(result.RequestId))
            {
                // 【A0】连回执都要回：否则客户端只看到"窗关了"，不知道这条根本没生效。
                SendAck(seat, ChoiceAck.Reject(result?.RequestId, ChoiceAck.Invalid));
                return false;
            }

            Pending pending = null;
            string reject = null;
            lock (_lock)
            {
                if (_pending.TryGetValue(result.RequestId, out pending))
                {
                    if (seat != 0 && pending.Seat != 0 && pending.Seat != seat)
                    {
                        reject = ChoiceAck.SeatMismatch;   // 不移除：继续等合法玩家（M4）
                    }
                    else
                    {
                        _pending.Remove(result.RequestId);
                    }
                }
                else
                {
                    reject = ChoiceAck.Stale;   // 超时后到达 / 重复提交
                }
            }

            if (reject != null)
            {
                if (reject == ChoiceAck.SeatMismatch)
                {
                    GDLogErr($"[NetworkInputGateway] 拒绝越权决策回包：请求 {result.RequestId} 属于座位 {pending?.Seat}，"
                        + $"却由座位 {seat} 提交（该请求继续等待合法玩家回答）");
                }
                else
                {
                    GDLogErr($"[NetworkInputGateway] 回包 {result.RequestId} 无可匹配的挂起请求"
                        + $"（超时后到达或重复提交，座位 {seat}）→ 回执 stale，该操作不会生效");
                }
                SendAck(seat, ChoiceAck.Reject(result.RequestId, reject));
                return reject == ChoiceAck.SeatMismatch;   // 保持旧返回值：越权 true / 未匹配 false
            }

            SendAck(seat, ChoiceAck.Accept(result.RequestId));
            pending?.Tcs.TrySetResult(result);
            return true;
        }

        /// <summary>
        /// 【A0】下发回执：定向到**提交回包的那条会话**（`seat`）。
        /// `seat &lt;= 0`（调用方无法提供座位）时只记录不下发——定位不到会话就无法回执，
        /// 这与旧行为一致，不会让老路径多出一条无法投递的消息。
        /// </summary>
        private void SendAck(int seat, ChoiceAck ack)
        {
            if (ack == null) return;
            LastAck = ack;
            AckCount++;
            if (seat <= 0) return;
            string sessionId = _seatToSession(seat);
            if (string.IsNullOrEmpty(sessionId)) return;
            try
            {
                _transport.SendToSession(sessionId,
                    NetEnvelope.Wrap(NetEnvelope.Types.ChoiceAck, ChoiceSerializer.SerializeAck(ack)));
            }
            catch (Exception ex)
            {
                // 回执失败不能影响主流程（回包本身已经处理完），只留痕
                GDLogErr($"[NetworkInputGateway] 回执发送失败（{ack}）：{ex.Message}");
            }
        }

        /// <summary>最近一条回执（测试观测口；生产仅作诊断）。</summary>
        public ChoiceAck LastAck { get; private set; }

        /// <summary>累计已生成的回执数（测试观测口）。</summary>
        public int AckCount { get; private set; }

        /// <summary>
        /// 【测试可观测·2026-10-29】当前**仍在等待玩家回答**的请求数（`seat` &gt; 0 时只数该座位）。
        ///
        /// 存在的理由：前端"决策窗已关、服务端还在等"这类缺陷，只从客户端看是发现不了的——
        /// 必须能同时读到"服务端还有没有未决请求"。本方法只读、不加锁外副作用，
        /// 供 `ChoiceLifecycleTests` 断言"回包被接受后该座位未决归零"。
        /// 注意（2026-10-29 P4′）：**关窗本身不再要求未决归零**——客户端是乐观 UI，关窗不等 ack；
        /// 判"回包是否生效"看 <see cref="LastAck"/> 与 `ChoiceAck`，不要再看关窗时机。
        /// </summary>
        public int PendingCount(int seat = 0)
        {
            lock (_lock)
            {
                if (seat <= 0) return _pending.Count;
                int n = 0;
                foreach (var kv in _pending)
                    if (kv.Value != null && kv.Value.Seat == seat) n++;
                return n;
            }
        }

        /// <summary>
        /// 【测试可观测·2026-12-02·WM084 重连】该座位当前**挂起中**的第一条请求（没有则 null）。
        ///
        /// 存在的理由：R37 裁定"重连后重发**同一个** RequestId、不重建请求"。网关级用例可以自己
        /// 记下发过的请求，但**对局级**用例（`Wm084ReconnectTests`）拿不到那条请求——它由引擎在
        /// 结算中创建。没有本方法就只能比"候选看起来一样"，比不出"是不是同一个请求"。
        /// 只读、不加锁外副作用，与 <see cref="PendingCount"/> / <see cref="LastAck"/> 同一性质。
        /// </summary>
        public ChoiceRequest PeekPendingRequest(int seat)
        {
            lock (_lock)
            {
                foreach (var kv in _pending)
                    if (kv.Value != null && (seat <= 0 || kv.Value.Seat == seat) && kv.Value.Req != null)
                        return kv.Value.Req;
                return null;
            }
        }

        /// <summary>
        /// 【Phase B】各类决策请求的默认超时（秒）：需玩家思考/多点选的窗口给更长时间，简单确认类较短。
        /// </summary>
        public static int TimeoutSecondsFor(ChoiceRequest.Kind kind)
        {
            switch (kind)
            {
                // 【第0回合·调度】开局调度：需玩家逐张点选手牌，按"选卡"同档给 60s；
                // 另由 TurnManager 每 5s 幂等重发一包（客户端可能在首包下发后才挂好战场页），只认最新一包的回包。
                case ChoiceRequest.Kind.SelectMulligan: return 60;
                case ChoiceRequest.Kind.SelectTriggerOrder: return 60;
                case ChoiceRequest.Kind.SelectTarget: return 60;
                case ChoiceRequest.Kind.SelectHandCard: return 60;   // 【P2】手牌选择（弃牌等）
                case ChoiceRequest.Kind.CombatInvestigation: return 60;
                case ChoiceRequest.Kind.CombatStrength: return NoTimeoutSeconds;
                case ChoiceRequest.Kind.CurbMarks: return 60;   // 【P4】遏制X 的按地区分配
                case ChoiceRequest.Kind.AreaAllocation: return 60;   // 【NP79】按地区分配一个总量（同档）
                case ChoiceRequest.Kind.Prediction: return 60;  // 【P4】预测X 的顶/底分配
                case ChoiceRequest.Kind.SelectZoneCard: return 60;   // 【K14】墓地/手牌选卡
                case ChoiceRequest.Kind.MultiTargetSlot: return 60;  // 【K15】多目标逐槽选择
                case ChoiceRequest.Kind.ConfirmTargets: return 30;   // 【K15】多目标确认面板（纯确认，短超时）
                case ChoiceRequest.Kind.SelectEffectMode: return 45;  // 【K16】模式分支"选择一项"
                case ChoiceRequest.Kind.NumberInput: return 60;       // 【K11】数值输入框（支付 N / 选数字）
                case ChoiceRequest.Kind.InspectCards: return 30;     // 【P3·H】检视（私密查看，纯确认）
                case ChoiceRequest.Kind.SelectPlayer: return 45;     // 【K24】玩家目标（选项少，短于选卡）
                case ChoiceRequest.Kind.SelectHandCards: return 60;  // 【K10】展示任意数量手牌（多选，与选卡同档）
                case ChoiceRequest.Kind.SelectCounter: return 45;     // 【XQ 批M】指示物类别（选项少，短于选卡）
                case ChoiceRequest.Kind.TextInput: return 60;         // 【XQ 批M】卡名输入（要打字，给足时间）
                case ChoiceRequest.Kind.SelectActivationCost: return 60;   // 【P2】激活代价选择（牺牲/标志，与选卡同档）
                case ChoiceRequest.Kind.DeckBottomOrder: return NoTimeoutSeconds;   // 【6-1·2026-11-08 用户口径】归位顺序**不设在线超时**：玩家不选就一直等（不要"60s 后自动按原序回底"的兜底）
                case ChoiceRequest.Kind.ForceChoice: return 45;
                case ChoiceRequest.Kind.PayOrTap: return 45;
                case ChoiceRequest.Kind.TieBreak: return 30;
                case ChoiceRequest.Kind.Concede: return 30;
                default: return DefaultTimeoutSeconds;
            }
        }

        /// <summary>默认超时（秒），用于未覆盖或非法返回值的回退。</summary>
        public const int DefaultTimeoutSeconds = 30;

        /// <summary>
        /// 【6-1·2026-11-08】**不设在线超时**的哨兵值。返回它的请求在玩家在线时**不起定时器**：
        /// 一直等玩家作答，不做"到点自动按原序回包"的兜底。
        ///
        /// 用户口径："一直不选顺序存在返回卡组顺序自动选择的情况，暂时不需要这个兜底。"
        /// 🔴 代价必须记住：客户端若永远不回包（窗被关掉/客户端崩），服务端这条决策就**永久挂着**。
        /// 所以消费方（`ArenaOl` 的归位窗）必须先保证"每个请求一定有人作答"——见热座串行队列
        /// （两个窗叠在一起时必然漏答一个）。掉线仍走 `OfflineGraceMs` 宽限，不受此值影响。
        /// </summary>
        public const int NoTimeoutSeconds = int.MaxValue;

        /// <summary>
        /// 可覆盖的超时提供者（返回秒），用于配置化/测试；返回 &lt;= 0 时回退默认值。
        /// 未设置时使用 <see cref="TimeoutSecondsFor"/> 的按 Kind 映射。
        /// </summary>
        public Func<ChoiceRequest, int> TimeoutProvider { get; set; }

        public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
        {
            var id = $"req_{++_seq}";
            req.RequestId = id;
            req.PlayerId = playerId;

            // 发布请求前已经落地的状态，两边都能看到，即使答者此时离线。
            _publishStateBeforeChoice?.Invoke();

            var tcs = new TaskCompletionSource<ChoiceResult>();
            var pending = new Pending { Tcs = tcs, Seat = playerId, Req = req };
            lock (_lock) _pending[id] = pending;

            Deliver(pending);
            return tcs.Task;
        }

        /// <summary>
        /// 下发（或重发）一条挂起请求，并按"在线/掉线"设置超时。
        ///
        /// 【掉线重连 · 2026-11-05】原实现在"座位没有会话"时**立刻按取消返回**，
        /// 于是掉线玩家只要正好被问到（选牌/弃牌/对抗…），服务端就替他做了"取消"——
        /// 在桌游里等于凭空损失一次选择。现在改为：**挂起等重连**，最多额外等 <see cref="OfflineGraceMs"/>。
        /// </summary>
        private void Deliver(Pending pending)
        {
            if (pending?.Req == null) return;

            lock (_lock) pending.Timer?.Stop();

            bool online = IsSeatOnline(pending.Seat);
            string sessionId = _seatToSession(pending.Seat);
            if (online && !string.IsNullOrEmpty(sessionId))
            {
                pending.LastSessionId = sessionId;
                pending.OfflineExtended = false;
                var projected = _projectChoice?.Invoke(pending.Req, pending.Seat) ?? pending.Req;
                _transport.SendToSession(sessionId,
                    NetEnvelope.Wrap(NetEnvelope.Types.ChoiceRequest, ChoiceSerializer.Serialize(projected)));
            }
            else
            {
                GDLogErr($"[NetworkInputGateway] 座位 {pending.Seat} 当前不在线，请求 {pending.Req.RequestId}"
                    + $"（{pending.Req.RequestKind}）挂起等待重连（不会替他做选择）");
            }

            StartTimeout(pending, online);
        }

        /// <summary>
        /// 起/重置该请求的超时定时器。
        /// 在线：按 `Kind` 的常规超时（30–60s）到点取消；
        /// 掉线：按 <see cref="OfflineGraceMs"/>（3 分钟）等重连，到期仍未回来才按取消收尾。
        /// 重发（<see cref="ResendPendingToSeat"/>）会先停掉旧定时器再起新的，避免两个定时器抢同一个请求。
        /// </summary>
        private void StartTimeout(Pending pending, bool online)
        {
            int seconds;
            if (!online)
            {
                seconds = OfflineGraceSeconds;
            }
            else
            {
                seconds = pending.Req.RequestKind == ChoiceRequest.Kind.CombatStrength
                    ? NoTimeoutSeconds
                    : TimeoutProvider?.Invoke(pending.Req) ?? TimeoutSecondsFor(pending.Req.RequestKind);
                if (seconds <= 0) seconds = DefaultTimeoutSeconds;
            }

            // 【6-1·2026-11-08】不设在线超时（哨兵值）⇒ 干脆不起定时器：玩家不选就一直等。
            // 注意这只影响"在线"分支；掉线宽限仍按 `OfflineGraceMs` 走（否则掉线玩家会把整局永久卡住）。
            if (seconds >= NoTimeoutSeconds)
            {
                Console.WriteLine($"[NetworkInputGateway] 请求 {pending.Req.RequestId}（{pending.Req.RequestKind}）不设超时：一直等玩家作答");
                lock (_lock) pending.Timer = null;
                return;
            }

            var timer = new System.Timers.Timer(seconds * 1000.0) { AutoReset = false };
            timer.Elapsed += (s, e) =>
            {
                string id = pending.Req.RequestId;

                // 到期时再看一眼在线状态：掉线且还没宽限过 → 再宽限一轮（只补一次，防止无限延长）
                if (!IsSeatOnline(pending.Seat) && !pending.OfflineExtended)
                {
                    pending.OfflineExtended = true;
                    GDLogErr($"[NetworkInputGateway] 座位 {pending.Seat} 仍掉线，请求 {id}（{pending.Req.RequestKind}）"
                        + $"再宽限 {OfflineGraceSeconds} 秒等重连");
                    StartTimeout(pending, online: false);
                    return;
                }

                Pending t = null;
                lock (_lock) { if (_pending.TryGetValue(id, out t)) _pending.Remove(id); }
                if (t == null) return;   // 已被回包/重连流程处理掉
                GDLogErr($"[NetworkInputGateway] 决策请求 {id}（{t.Req?.RequestKind}）超时未回 → 按取消继续（座位 {t.Seat}）");
                t.Tcs.TrySetResult(new ChoiceResult { RequestId = id, Cancelled = true });
            };
            lock (_lock) pending.Timer = timer;
            timer.Start();
        }

        /// <summary>该座位当前是否在线（未注入判定器时一律视为在线，保持单测/回环路径的旧行为）。</summary>
        private bool IsSeatOnline(int seat) => _seatOnline == null || _seatOnline(seat);

        /// <summary>
        /// 【掉线重连】把该座位所有挂起中的请求**重新下发**一遍（重连成功后由房间层调用）。
        /// 返回重发的条数（0 = 掉线时服务端并没有在等他做选择）。
        /// </summary>
        public int ResendPendingToSeat(int seat)
        {
            var list = new List<Pending>();
            lock (_lock)
            {
                foreach (var kv in _pending)
                    if (kv.Value != null && kv.Value.Seat == seat) list.Add(kv.Value);
            }
            foreach (var p in list) Deliver(p);
            return list.Count;
        }

        private static void GDLogErr(string msg) => Console.Error.WriteLine(msg);
    }
}
