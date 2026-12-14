using System.Collections.Generic;
using Script.IO;

namespace Script.Net
{
    /// <summary>
    /// 【B-2·2026-11-10】**服务端侧：某座位的快照下发流**。
    ///
    /// 职责：记住"上一份**已发给该座位**的快照长什么样"，据此决定这一包发全量还是增量。
    ///
    /// 🔴 基准必须是**过滤后**的快照（`SnapshotFilter.ForPlayer` 的产物），不能是服务端完整真相：
    /// 否则"对手手牌"在服务端眼里的内容变化会被算进增量，客户端收到的 `Changed` 里就会带上
    /// 本不该看到的卡面字段（信息隔离直接破防）。
    ///
    /// 🔴 基准只存 **uid → 指纹**（不存整份快照）：一个座位 ~116 项 ≈ 10KB 内存，
    /// 相比"留住整份过滤后快照（~100KB/座位）"省一个数量级，房间数上来才有意义。
    /// 代价是"变没变"只能靠指纹判（而不是逐字段比较），故指纹必须是**全字段**的（见 `ZoneCardHash`）。
    /// </summary>
    public sealed class SnapshotStreamState
    {
        /// <summary>每隔多少包强制插一个全量关键帧（自愈：客户端万一漏包也能在有限步内重新对齐）。</summary>
        public const int DefaultKeyframeEvery = 24;

        private readonly Dictionary<string, long> _hash = new Dictionary<string, long>();
        private readonly List<string> _scratchOrder = new List<string>();

        /// <summary>上一包地区牌堆的指纹（`ReuseWorldDeck` 的判据）。</summary>
        private readonly SnapshotHistory _history = new();
        public bool EnableHistoryDelta { get; set; }
        private long _worldDeckHash;
        private bool _hasWorldDeckHash;

        /// <summary>本座位流已发出的包数（同时是最后一份的序号）。</summary>
        public int Seq { get; private set; }

        /// <summary>是否已有基准（false ⇒ 下一包必须全量）。</summary>
        public bool HasBase => Seq > 0;

        /// <summary>关键帧间隔（≤0 = 不插关键帧，仅调试/测试用）。</summary>
        public int KeyframeEvery { get; set; } = DefaultKeyframeEvery;

        /// <summary>上一包是否为增量（测试/诊断观测点）。</summary>
        public bool LastWasDelta { get; private set; }

        /// <summary>上一包报文长度（字符数，测试/诊断观测点）。</summary>
        public int LastWireLength { get; private set; }

        /// <summary>上一包增量里新增 / 变化的卡数（观测点）。</summary>
        public int LastAddedCount { get; private set; }
        public int LastChangedCount { get; private set; }

        /// <summary>上一包是否复用了地区牌堆（未重发）。</summary>
        public bool LastWorldDeckReused { get; private set; }

        /// <summary>清空基准（换局 / 座位重绑 / 重连补发前调用）：下一包回到全量。</summary>
        public void Reset()
        {
            _hash.Clear();
            _history.Reset();
            _worldDeckHash = 0L;
            _hasWorldDeckHash = false;
            Seq = 0;
            LastWasDelta = false;
            LastWireLength = 0;
            LastAddedCount = 0;
            LastChangedCount = 0;
        }

        /// <summary>
        /// 产出这一包的报文（以 `SNAP:` 或 `SNAPD:` 开头），并推进内部流状态。
        /// 调用方拿到后直接 `SendToSession` 即可，不需要自己判"该发全量还是增量"。
        /// </summary>
        public string BuildWire(GameSnapshot view)
        {
            if (view == null) return null;

            int prevSeq = Seq;
            Seq++;

            // ---- 一趟算完"新指纹表"，同时分类 ----
            List<ZoneCardRef> added = null, changed = null;
            _scratchOrder.Clear();
            var zones = view.Zones;
            var nextHash = new Dictionary<string, long>(zones?.Count ?? 0);
            if (zones != null)
            {
                for (int i = 0; i < zones.Count; i++)
                {
                    var z = zones[i];
                    if (z == null || string.IsNullOrEmpty(z.Uid)) continue;   // 防御：坏条目直接略过（两端都不认它）
                    long h = ZoneCardHash.Of(z);
                    _scratchOrder.Add(z.Uid);
                    nextHash[z.Uid] = h;
                    if (!HasBase) continue;                                  // 关键帧不需要分类
                    if (!_hash.TryGetValue(z.Uid, out long old)) (added ??= new List<ZoneCardRef>()).Add(z);
                    else if (old != h) (changed ??= new List<ZoneCardRef>()).Add(z);
                }
            }

            bool keyframe = !HasBase || (KeyframeEvery > 0 && prevSeq % KeyframeEvery == 0);

            // 地区牌堆（25KB 的隐藏占位）指纹：未变就不重发（见 SnapshotDelta.ReuseWorldDeck）
            long wdHash = HashWorldDeck(view.WorldDeckCards);
            bool reuseWorldDeck = HasBase && _hasWorldDeckHash && wdHash == _worldDeckHash;   // 判据：有基准且指纹相同
            _worldDeckHash = wdHash;
            _hasWorldDeckHash = true;

            // 基准换新（无论全量还是增量，之后都要按这一份比）
            _hash.Clear();
            foreach (var kv in nextHash) _hash[kv.Key] = kv.Value;

            if (keyframe)
            {
                if (EnableHistoryDelta) _history.Capture(view);
                LastWasDelta = false;
                LastAddedCount = 0;
                LastChangedCount = 0;
                LastWorldDeckReused = false;
                var full = SnapshotSerializer.SnapPrefix + SnapshotSerializer.Serialize(view);
                LastWireLength = full.Length;
                return full;
            }

            var delta = new SnapshotDelta
            {
                Seq = Seq,
                BaseSeq = prevSeq,
                Snap = view,
                ZoneOrder = new List<string>(_scratchOrder),
                ZoneAdded = added ?? new List<ZoneCardRef>(),
                ZoneChanged = changed ?? new List<ZoneCardRef>(),
                ReuseWorldDeck = reuseWorldDeck,
            };
            if (EnableHistoryDelta) _history.Encode(delta);
            LastWasDelta = true;
            LastAddedCount = delta.ZoneAdded.Count;
            LastChangedCount = delta.ZoneChanged.Count;
            LastWorldDeckReused = reuseWorldDeck;
            var wire = SnapshotSerializer.DeltaPrefix + SnapshotSerializer.SerializeDelta(delta);
            LastWireLength = wire.Length;
            return wire;
        }

        /// <summary>地区牌堆指纹（元素顺序敏感：牌堆顶序是语义的一部分）。</summary>
        private static long HashWorldDeck(List<ZoneCardRef> cards)
        {
            if (cards == null) return 0x5EED_0000L;
            long h = 0x5EED_0001L + cards.Count;
            for (int i = 0; i < cards.Count; i++)
                h = unchecked(h * 1099511628211L + ZoneCardHash.Of(cards[i]));
            return h;
        }
    }

    /// <summary>
    /// 【B-2·2026-11-10】**客户端侧：把 `SNAP:` / `SNAPD:` 两种报文统一还原成完整快照**。
    ///
    /// 设计要点（照 B-3 的教训写）：
    ///  - 还原发生在**收包边界**，即 `ApplySnapshot` 之前 ⇒ 下游（`SnapshotApplicationQueue`、
    ///    `SnapshotDiff`、账本/规划器、`CardFlyLayer`）看到的永远是完整快照，一个字都不用改；
    ///  - 客户端队列本来就会**同帧合并**（只留最后一份），所以绝不能把"增量包"直接塞进队列 ——
    ///    丢掉中间任何一个增量，后面的基准就全错。这里先展开再入队，合并的是完整状态，语义不变。
    ///
    /// 失配处理：只在"基准对不上"时拒绝该包并**一直等到下一个关键帧**（服务端每
    /// `SnapshotStreamState.DefaultKeyframeEvery` 包插一个）。宁可短暂停在上一帧，也不要在错误基准上
    /// 拼出一份"看起来正常、其实是脏的"状态 —— 后者会以"某张牌数值不对"的形式在几回合后才暴露。
    /// </summary>
    public sealed class SnapshotStreamAssembler
    {
        /// <summary>已还原的最新完整快照（增量应用在它之上）。</summary>
        public GameSnapshot Last => _last;

        /// <summary>已应用的最后一包序号（0 = 刚收全量，下一增量无条件采纳）。</summary>
        public int LastSeq => _lastSeq;

        /// <summary>关键帧 / 增量包各自的计数（测试与诊断观测点）。</summary>
        public int KeyframeCount { get; private set; }
        public int DeltaCount { get; private set; }

        /// <summary>因基准缺失/失配被丢弃的增量包数（>0 就说明流断了，应尽快自愈）。</summary>
        public int RejectedCount { get; private set; }

        private GameSnapshot _last;
        private int _lastSeq;
        private bool _hasBase;

        /// <summary>
        /// 是否已放弃对齐、只等下一个关键帧。
        ///
        /// 🔴 为什么不能用 `_lastSeq = 0` 兼职表示这个状态：`_lastSeq == 0` 的语义是
        /// **"刚收完整量、本地还没有可比序号，下一个增量无条件采纳"**。失配时若把它清零，
        /// 下一个增量就会被无条件下采纳到一个**错的基准**上，拼出一份"看起来正常、其实是脏的"状态
        /// —— 这种错会以"某张牌数值不对"的形式在几回合后才暴露。宁可停下等关键帧。
        /// </summary>
        private bool _needsKeyframe;

        /// <summary>换局 / 重建视图 / 重新绑定会话时清空（之后必须等一份全量）。</summary>
        public void Reset()
        {
            _last = null;
            _lastSeq = 0;
            _hasBase = false;
            _needsKeyframe = false;
            KeyframeCount = 0;
            DeltaCount = 0;
            RejectedCount = 0;
        }

        /// <summary>该报文是否属于"快照族"（全量或增量）。分发点用它替代裸 `StartsWith(SnapPrefix)`。</summary>
        public static bool IsSnapshotMessage(string message)
            => !string.IsNullOrEmpty(message)
               && (message.StartsWith(SnapshotSerializer.SnapPrefix, System.StringComparison.Ordinal)
                   || message.StartsWith(SnapshotSerializer.DeltaPrefix, System.StringComparison.Ordinal));

        /// <summary>
        /// 该报文是否**全量**快照（`SNAP:`）。
        /// 用于"要把 payload 原样转给第三方订阅者"的场合（`ClientSession.OnMatchEnvelope`、机器人客户端）：
        /// 增量包的 payload 只是"除 Zones 外的状态 ＋ 差分"，订阅者不能直接当完整快照用，
        /// 拿 `SnapPrefix.Length` 去截还会把 `D:` 留在串首 ⇒ 只能整条跳过，等下一个关键帧。
        /// </summary>
        public static bool IsFullSnapshot(string message)
            => !string.IsNullOrEmpty(message)
               && message.StartsWith(SnapshotSerializer.SnapPrefix, System.StringComparison.Ordinal);

        /// <summary>
        /// 吃进一条报文并产出**完整快照**。
        /// 返回值：true＝拿到了可用快照；false＝这条不是快照 / 解析失败 / 增量基准失配（原因写 `LastError`）。
        /// </summary>
        public bool TryAccept(string message, out GameSnapshot snap)
        {
            snap = null;
            LastError = null;
            if (string.IsNullOrEmpty(message)) return false;

            if (message.StartsWith(SnapshotSerializer.SnapPrefix, System.StringComparison.Ordinal))
            {
                var full = SnapshotSerializer.Deserialize(message.Substring(SnapshotSerializer.SnapPrefix.Length));
                if (full == null)
                {
                    LastError = "全量快照解析失败";
                    return false;
                }
                _last = full;
                _hasBase = true;
                _needsKeyframe = false;
                _lastSeq = 0;          // 关键帧不带序号 ⇒ 下一增量无条件采纳并记录其 Seq
                KeyframeCount++;
                snap = full;
                return true;
            }

            if (!message.StartsWith(SnapshotSerializer.DeltaPrefix, System.StringComparison.Ordinal))
                return false;

            var delta = SnapshotSerializer.DeserializeDelta(
                message.Substring(SnapshotSerializer.DeltaPrefix.Length));
            if (delta?.Snap == null)
            {
                LastError = "增量快照解析失败";
                RejectedCount++;
                _needsKeyframe = true;   // 链路已断，等关键帧
                return false;
            }
            if (!_hasBase)
            {
                LastError = "增量先于全量到达（无基准）";
                RejectedCount++;
                return false;
            }
            if (_needsKeyframe)
            {
                LastError = "已放弃对齐，等关键帧（本包 base=" + WebSafeText.Int(delta.BaseSeq) + "）";
                RejectedCount++;
                return false;
            }
            if (_lastSeq != 0 && delta.BaseSeq != _lastSeq)
            {
                LastError = "增量基准失配：本包 base=" + WebSafeText.Int(delta.BaseSeq)
                            + " 本地=" + WebSafeText.Int(_lastSeq);
                RejectedCount++;
                _needsKeyframe = true;   // 往后一律拒收，直到关键帧
                return false;
            }

            var rebuilt = SnapshotDeltaApply.Apply(_last, delta);
            if (rebuilt == null)
            {
                _needsKeyframe = true;
                LastError = "Snapshot delta baseline mismatch";
                RejectedCount++;
                return false;
            }

            _last = rebuilt;
            _lastSeq = delta.Seq;
            DeltaCount++;
            snap = rebuilt;
            return true;
        }

        /// <summary>是否在"等关键帧"状态（诊断/测试观测点）。</summary>
        public bool NeedsKeyframe => _needsKeyframe;

        /// <summary>最近一次被拒绝的原因（null = 正常）。</summary>
        public string LastError { get; private set; }
    }
}
