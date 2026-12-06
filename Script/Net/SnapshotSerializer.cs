using System.Text.Json;
using System.Text.Json.Serialization;

namespace Script.Net
{
    /// <summary>
    /// 【C/S 化 P1-B】快照序列化工具：将 GameSnapshot 转为可网络下发的纯文本（JSON）。
    ///
    /// 用于：
    /// - 服务端向客户端下发"当前局面应长什么样"（客户端按此重建/更新 UI，不重算规则）
    /// - 断线重连：客户端重连后请求最新快照恢复
    /// - 历史回溯（D44 雏形）：周期性快照存档
    ///
    /// 纪律：仅依赖 System.Text.Json（纯托管），不引入 Godot 序列化器，保证 Headless 服务端可用。
    /// 所有类型（GameSnapshot/ZoneCardRef/...）均定义在 Net/ 下且为纯数据，无 Godot 类型字段。
    /// </summary>
    public static class SnapshotSerializer
    {
        /// <summary>
        /// 快照报文前缀（**唯一真相源**）：对局通道上"快照"与信封消息（`V2:<type>|…`）共用一条连接，
        /// 靠本前缀区分。服务端下发、客户端识别、以及对局宿主（`MatchHost`）都必须引用本常量。
        /// </summary>
        public const string SnapPrefix = "SNAP:";

        /// <summary>
        /// 【B-2·2026-11-10】**增量快照**报文前缀。与 <see cref="SnapPrefix"/> 是同一条连接上的两种快照包：
        /// 全量＝完整真相，增量＝"以上一包为基准的 Zones 补丁 + 其余字段全量"（见 `SnapshotDelta`）。
        ///
        /// 🔴 两者**不能用同一个前缀**（例如 `SNAP:` + 首字符区分）：现有全部解析点、冒烟工具与测试都按
        /// `StartsWith(SnapPrefix)` 判断"这是快照"，共用一个前缀会让"把增量当全量反序列化"变成默认行为，
        /// 结果是静默拿到一份 `Zones` 为空的快照（战场一片空白，且日志毫无线索）。
        /// 统一入口是 <see cref="SnapshotStreamAssembler"/>，分发点不要再自己判前缀。
        /// </summary>
        public const string DeltaPrefix = "SNAPD:";


        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            // 关键：GameSnapshot/ZoneCardRef/PlayerSnapshot 等均为 public 字段（field），
            // System.Text.Json 默认忽略字段，必须显式 IncludeFields 才能序列化往返不丢数据。
            IncludeFields = true,
        };

        public static string Serialize(GameSnapshot snap)
        {
            if (snap == null) return "null";
            return JsonSerializer.Serialize(snap, Options);
        }

        public static GameSnapshot Deserialize(string json)
        {
            if (string.IsNullOrEmpty(json) || json == "null") return null;
            return JsonSerializer.Deserialize<GameSnapshot>(json, Options);
        }

        /// <summary>
        /// 【B-2】序列化增量包。**关键点**：把 `delta.Snap.Zones` 临时摘下再序列化，
        /// 这样"除 Zones 之外的状态"随快照类型自动随行 —— 以后给 `GameSnapshot` 加字段，
        /// 增量包不需要再抄一遍字段表（少一处必漏的地方）。
        /// 摘下-还原放在 try/finally 里：中途抛异常也不会把调用方手里那份快照的 Zones 弄丢。
        /// </summary>
        public static string SerializeDelta(SnapshotDelta delta)
        {
            if (delta == null) return "null";
            if (delta.Snap == null) return JsonSerializer.Serialize(delta, Options);

            var zones = delta.Snap.Zones;
            delta.Snap.Zones = EmptyZones;
            var worldDeck = delta.Snap.WorldDeckCards;
            // 地区牌堆未变 ⇒ 不写（客户端沿用基准；见 SnapshotDelta.ReuseWorldDeck 的体积说明）
            if (delta.ReuseWorldDeck) delta.Snap.WorldDeckCards = null;
            try { return JsonSerializer.Serialize(delta, Options); }
            finally
            {
                delta.Snap.Zones = zones;
                delta.Snap.WorldDeckCards = worldDeck;
            }
        }

        public static SnapshotDelta DeserializeDelta(string json)
        {
            if (string.IsNullOrEmpty(json) || json == "null") return null;
            return JsonSerializer.Deserialize<SnapshotDelta>(json, Options);
        }

        /// <summary>序列化时临时顶替 Zones 的空表（只读用途，**不得**被写入元素）。</summary>
        private static readonly System.Collections.Generic.List<ZoneCardRef> EmptyZones
            = new System.Collections.Generic.List<ZoneCardRef>();
    }
}
