using System.Text.Json;
using System.Text.Json.Serialization;

namespace Script.Net
{
    /// <summary>
    /// 【行动权计时 · 2026-11-05】服务端每秒下发的**时钟快照**（信封类型 `action_clock`），
    /// 唯一用途是驱动战场页那条倒计时进度条。
    ///
    /// 为什么单独发一条轻量消息，而不是塞进整局快照：
    ///   · 整局快照只在**状态变化**时下发（出牌/结算），倒计时需要**时间驱动**；
    ///   · 把秒数塞进快照会让"每秒一次全量快照"变成常态，带宽与客户端重建成本都不划算。
    /// 报文只有 4 个整数，2 人房间每秒 2 条，开销可忽略。
    ///
    /// 剩余时间用**毫秒**：客户端按 `remaining / total` 画比例，不必自己推算服务端时钟。
    /// </summary>
    public class ActionClockSnap
    {
        /// <summary>当前持有行动权的座位（1/2）。0 = 没有行动权（开局调度阶段，双方各自计时）。</summary>
        public int PrioritySeat;

        /// <summary>座位1 的剩余毫秒（-1 = 该座位没有在计时）。</summary>
        public int Seat1RemainingMs = -1;

        /// <summary>座位2 的剩余毫秒（-1 = 该座位没有在计时）。</summary>
        public int Seat2RemainingMs = -1;

        /// <summary>单次时限（毫秒），用于把剩余量换算成进度条比例。</summary>
        public int TotalMs;
    }

    /// <summary>`ActionClockSnap` 的序列化（与大厅协议分开：这是**对局通道**消息，不该依赖大厅层的序列化器）。</summary>
    public static class ActionClockCodec
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            IncludeFields = true,
        };

        public static string Serialize(ActionClockSnap snap)
            => snap == null ? null : JsonSerializer.Serialize(snap, Options);

        public static ActionClockSnap Deserialize(string json)
            => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ActionClockSnap>(json, Options);
    }
}
