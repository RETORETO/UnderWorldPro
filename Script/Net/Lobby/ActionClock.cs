using System;
using System.Collections.Generic;

namespace Script.Net.Lobby
{
    /// <summary>
    /// 【行动权超时 · 2026-11-05】**3 分钟计时器**（纯托管，不依赖 Godot / Manager / UI）。
    ///
    /// 规则（需求确认结果）：
    ///  · **所有玩家**都适用：拿到行动权的人，距上次行动满 3 分钟判负（不只是掉线玩家）；
    ///  · **计时不累计**：每次"获得行动权"或"本人完成一次行动"都直接重置为**满 3 分钟**，
    ///    不做"剩余时间结转/累加"——这就是需求里的"不累计"；
    ///  · 什么算一次行动：出牌等意图、让过、决策回包、开局调度上报（由 `MatchHost` 在收到上行消息时打点）；
    ///  · 心跳**不算**行动（否则挂机党只要客户端还在发心跳就永不判负）。
    ///
    /// 为什么单独抽一个类：
    ///   · `LobbyServer.Tick` 是纯托管层，不能直接读 Godot 侧的对局状态；
    ///   · 计时逻辑（重置/超时/多座位并行）值得单测，塞进 `MatchHost` 就只能靠联机冒烟验证；
    ///   · 开局调度阶段没有行动权（`PriorityPlayerId == 0`），需要**双方并行计时**，不是"单人所有格"模型。
    ///
    /// 时间基准一律用 `Environment.TickCount64`（毫秒，单调递增，不受系统时钟调整影响）。
    /// </summary>
    public sealed class ActionClock
    {
        /// <summary>默认时限：3 分钟。</summary>
        public const int DefaultTimeoutMs = 3 * 60 * 1000;

        private readonly int _timeoutMs;

        /// <summary>座位 → 到点时刻（毫秒）。同一座位只有一条；多座位可并行（开局调度阶段就是两人并行）。</summary>
        private readonly Dictionary<int, long> _deadline = new Dictionary<int, long>();

        public ActionClock(int timeoutMs = DefaultTimeoutMs)
        {
            _timeoutMs = timeoutMs > 0 ? timeoutMs : DefaultTimeoutMs;
        }

        /// <summary>时限（毫秒）。</summary>
        public int TimeoutMs => _timeoutMs;

        /// <summary>该座位是否正在计时。</summary>
        public bool IsTiming(int seat) => _deadline.ContainsKey(seat);

        /// <summary>当前正在计时的座位（升序，供调试/快照）。</summary>
        public List<int> TimingSeats()
        {
            var list = new List<int>(_deadline.Count);
            foreach (var kv in _deadline) list.Add(kv.Key);
            list.Sort();
            return list;
        }

        /// <summary>
        /// 给该座位开/重置计时（获得行动权、或开局调度窗口开启）。
        /// **直接覆盖为满 3 分钟**，不与旧剩余相加 —— 这就是"计时不累计"。
        /// </summary>
        public void Reset(int seat, long nowMs)
        {
            if (seat != 1 && seat != 2) return;
            _deadline[seat] = nowMs + _timeoutMs;
        }

        /// <summary>取消某座位的计时（换人、该玩家已上报调度、对局结束）。</summary>
        public void ClearSeat(int seat) => _deadline.Remove(seat);

        /// <summary>清空全部计时（行动权整体转移 / 对局结束 / 停服）。</summary>
        public void ClearAll() => _deadline.Clear();

        /// <summary>
        /// 打点一次"行动"：**只在该座位正在计时时**才把它重置为满 3 分钟。
        /// 为什么必须加这个前置条件：对手在错误的时机发消息（越权意图、重复回包）不该给**正在思考的人**续命。
        /// </summary>
        public void MarkAction(int seat, long nowMs)
        {
            if (!_deadline.ContainsKey(seat)) return;
            _deadline[seat] = nowMs + _timeoutMs;
        }

        /// <summary>
        /// 检查是否有座位到点。返回超时的座位号（1/2），没有则返回 0。
        /// 命中即**移除**该条，避免同一座位被重复判负（判负后对局结束，但 `Tick` 可能在同一帧被多次调用）。
        /// 两人同时超时（极端：双方都挂机）时返回**先到点**的那个，另一方留到下一次 `Tick` 再判。
        /// </summary>
        public int CheckExpired(long nowMs)
        {
            int loser = 0;
            long earliest = long.MaxValue;
            foreach (var kv in _deadline)
            {
                if (kv.Value > nowMs) continue;
                if (kv.Value < earliest) { earliest = kv.Value; loser = kv.Key; }
            }
            if (loser != 0) _deadline.Remove(loser);
            return loser;
        }

        /// <summary>剩余毫秒（未计时返回 -1）。供倒计时进度条下发。</summary>
        public int RemainingMs(int seat, long nowMs)
        {
            if (!_deadline.TryGetValue(seat, out long deadline)) return -1;
            long left = deadline - nowMs;
            if (left < 0) left = 0;
            return left > int.MaxValue ? int.MaxValue : (int)left;
        }
    }
}
