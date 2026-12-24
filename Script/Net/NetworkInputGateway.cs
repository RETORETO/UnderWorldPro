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
        private Func<int, string> _seatToSession;

        /// <summary>
        /// 【掉线重连 · 2026-11-05】座位 → 该座位当前是否**在线**。
        /// 为 null 时一律视为在线（回环/单测的旧行为不变）。
        /// 有了它，网关才能在"玩家掉了但服务端正在等他选牌"时选择**挂起等重连**而不是替他取消。
        /// </summary>
        private Func<int, bool> _seatOnline;
        private Action _publishStateBeforeChoice;
        private Func<ChoiceRequest, int, ChoiceRequest> _projectChoice;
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
        }

        // MatchHost 使用同一行动时钟管理所有决策。重发只负责投递，不能当作新的等待。
        internal Action<int> ChoiceOpened { private get; set; }
        internal Action<int> ChoiceAnswered { private get; set; }
        internal Action CheckDeadline { private get; set; }
        private volatile bool _closed;

        // Keep the awaited tasks alive. A replacement gateway would strand the effect.
        internal void ResumeFromReplay(NetworkInputGateway live)
        {
            lock (_lock)
            {
                Timeline = live.Timeline;
                _seatToSession = live._seatToSession;
                _seatOnline = live._seatOnline;
                _publishStateBeforeChoice = live._publishStateBeforeChoice;
                _projectChoice = live._projectChoice;
                ChoiceOpened = live.ChoiceOpened;
                ChoiceAnswered = live.ChoiceAnswered;
                CheckDeadline = live.CheckDeadline;
                AckIssued = live.AckIssued;
                var entries = new List<Pending>(_pending.Values);
                _pending.Clear();
                foreach (var entry in entries)
                {
                    entry.Req.RequestId = $"t{Timeline}_{entry.Req.RequestId}";
                    _pending.Add(entry.Req.RequestId, entry);
                }
                Replaying = false;
            }
        }

        internal void AddPendingState(ref HashCode hash)
        {
            lock (_lock)
            {
                if (_pending.Count == 0) return;
                hash.Add(_pending.Count);
                foreach (var entry in _pending.Values)
                {
                    var req = entry.Req;
                    hash.Add((entry.Seat, req.RequestKind, req.SourceUid, req.SelectCount));
                    if (req.OptionUids != null)
                        foreach (var uid in req.OptionUids) hash.Add(uid);
                }
            }
        }

        internal ChoiceRequest FindPending(string id, int seat)
        {
            lock (_lock)
                return id != null && _pending.TryGetValue(id, out var pending)
                    && (seat == 0 || pending.Seat == seat) ? pending.Req : null;
        }

        /// <summary>
        /// 对局结束或停止托管时解除所有挂起请求的引用。不得向引擎回填取消、默认答案或异常：
        /// 这些都会唤醒 await 后面的结算逻辑，可能在胜负已定后继续改动牌局。
        /// </summary>
        internal void Close()
        {
            lock (_lock)
            {
                _closed = true;
                _pending.Clear();
            }
            ChoiceOpened = null;
            ChoiceAnswered = null;
            CheckDeadline = null;
        }

        // 挂起的请求：key = 请求唯一 id，value = 完成源。收到回包按 CorrelationId 匹配。
        // 真实网络下 OnClientMessage 可能在传输回调线程触发，故用 lock 保护字典（P3 并发安全）。
        private readonly Dictionary<string, Pending> _pending =
            new Dictionary<string, Pending>();
        private readonly object _lock = new object();
        // 重放时仍走同一套挂起、校验和异步续算，不向玩家发旧问题。
        internal bool Replaying { get; set; }
        internal int Timeline { get; set; }
        internal int Sequence { get => _seq; set => _seq = value; }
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
            // 任何入口（含单场直连）都须在摘除请求、发送成功回执和恢复引擎之前核对截止时间。
            CheckDeadline?.Invoke();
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

            ChoiceAnswered?.Invoke(pending.Seat);
            SendAck(seat, ChoiceAck.Accept(result.RequestId));
            // 回环传输可能在发送回执时同步触发下一条消息乃至终局。
            if (!_closed) pending.Tcs.TrySetResult(result);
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
            AckIssued?.Invoke(seat, ack);
            if (seat <= 0 || Replaying) return;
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
        internal Action<int, ChoiceAck> AckIssued { get; set; }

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

        public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
        {
            var tcs = new TaskCompletionSource<ChoiceResult>();
            if (_closed) return tcs.Task;
            var id = $"req_{System.Threading.Interlocked.Increment(ref _seq)}";
            if (Timeline != 0) id = $"t{Timeline}_{id}";
            req.RequestId = id;
            req.PlayerId = playerId;

            // 发布请求前已经落地的状态，两边都能看到，即使答者此时离线。
            _publishStateBeforeChoice?.Invoke();

            var pending = new Pending { Tcs = tcs, Seat = playerId, Req = req };
            lock (_lock)
            {
                if (_closed) return tcs.Task;
                _pending[id] = pending;
            }
            // 先登记等待，再下发。回环对端可能同步作答。
            ChoiceOpened?.Invoke(playerId);
            if (!Replaying) Deliver(pending);
            return tcs.Task;
        }

        /// <summary>无论是否在线都沿用同一个请求、同一截止时间。断线时等重连或由宿主判负。</summary>
        private void Deliver(Pending pending)
        {
            lock (_lock)
            {
                if (!_pending.ContainsKey(pending.Req.RequestId)) return;
            }
            string sessionId = _seatToSession(pending.Seat);
            if (IsSeatOnline(pending.Seat) && !string.IsNullOrEmpty(sessionId))
            {
                var projected = _projectChoice?.Invoke(pending.Req, pending.Seat) ?? pending.Req;
                _transport.SendToSession(sessionId,
                    NetEnvelope.Wrap(NetEnvelope.Types.ChoiceRequest, ChoiceSerializer.Serialize(projected)));
            }
            else
            {
                GDLogErr($"[NetworkInputGateway] 座位 {pending.Seat} 当前不在线，请求 {pending.Req.RequestId}"
                    + $"（{pending.Req.RequestKind}）挂起等待重连（不会替他做选择）");
            }
        }

        /// <summary>该座位当前是否在线（未注入判定器时一律视为在线，保持单测/回环路径的旧行为）。</summary>
        private bool IsSeatOnline(int seat) => _seatOnline == null || _seatOnline(seat);

        /// <summary>
        /// 【掉线重连】把该座位所有挂起中的请求**重新下发**一遍（重连成功后由房间层调用）。
        /// 返回重发的条数（0 = 掉线时服务端并没有在等他做选择）。
        /// </summary>
        public int ResendPendingToSeat(int seat)
        {
            CheckDeadline?.Invoke();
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
