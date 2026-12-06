namespace Script.Net
{
    /// <summary>
    /// 【A0·2026-10-29】服务端对一条 `ChoiceResult` 的**处理回执**（S→C）。
    ///
    /// 为什么必须有它：回包是"发出"与"生效"两件事，而客户端过去只知道自己发了。
    /// 服务端拒绝（越权 / 已超时 / 回包无法解析）时既不回话也不改状态，
    /// 客户端于是看到一个"窗已关、无入口、服务端还在等"的幽灵态——
    /// 玩家那次操作会在超时后被 fail-closed 丢弃，而且**没有任何提示**。
    ///
    /// 设计口径（用户 2026-10-29 定稿，见《测试规范》§七之三 P4′）：
    ///   · **乐观 UI**：关窗仍立即发生，不等 ack；ack 只用于"事后知道结果"。
    ///   · 仅 `Ok == false` 需要在界面上可见；`Ok == true` 静默。
    ///   · **无 ack 不是失败**（旧服务端/消息丢失），一律按"未知"处理，绝不自动重发——
    ///     自动重发在回包其实已生效时会造成重复决策（同一张卡打两次）。
    ///
    /// 四个 reason 取值都对应服务端 `NetworkInputGateway.TryHandleResult` 的一个真实分支，
    /// 不是预留：`accepted` / `seat_mismatch` / `stale` / `invalid`。
    /// </summary>
    public class ChoiceAck
    {
        /// <summary>回包已被接受，挂起请求已完成（对应 `Answered`）。</summary>
        public const string Accepted = "accepted";
        /// <summary>提交者座位与请求目标座位不一致（越权），请求**继续等待**合法玩家。</summary>
        public const string SeatMismatch = "seat_mismatch";
        /// <summary>该 `RequestId` 已不在挂起表里（超时后到达 / 重复回包）。</summary>
        public const string Stale = "stale";
        /// <summary>回包报文无法解析或缺 `RequestId`。</summary>
        public const string Invalid = "invalid";

        /// <summary>被回执的那条回包。</summary>
        public string RequestId { get; set; }

        /// <summary>是否被接受。</summary>
        public bool Ok { get; set; }

        /// <summary>见 `Accepted`/`SeatMismatch`/`Stale`/`Invalid`；`Ok == true` 时为 <see cref="Accepted"/>。</summary>
        public string Reason { get; set; }

        public static ChoiceAck Accept(string requestId)
            => new ChoiceAck { RequestId = requestId, Ok = true, Reason = Accepted };

        public static ChoiceAck Reject(string requestId, string reason)
            => new ChoiceAck { RequestId = requestId, Ok = false, Reason = reason };

        public override string ToString()
            => $"ChoiceAck({RequestId}, ok={Ok}, reason={Reason})";
    }
}
