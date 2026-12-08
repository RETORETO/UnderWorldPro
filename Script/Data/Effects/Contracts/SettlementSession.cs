using System.Collections.Generic;

namespace Script.Data.Effects.Contracts
{
    /// <summary>【S07】一次"效果链结算"的生命周期状态。</summary>
    public enum SettlementState
    {
        /// <summary>尚未开始（刚构造、或上一局遗留对象）。</summary>
        Idle = 0,

        /// <summary>正在执行（同步段在跑，或已续算完在跑下一段）。</summary>
        Active = 1,

        /// <summary>等玩家回包（决策持锁在握）。</summary>
        AwaitingInput = 2,

        /// <summary>整条链确实跑完（终态）。</summary>
        Completed = 3,

        /// <summary>整条链被放弃：换局 / 无法继续（终态）。**不是**"玩家点了取消"。</summary>
        Aborted = 4,
    }

    /// <summary>
    /// 【S07·SETTLEMENT.SESSION】一次结算会话的**唯一状态所有者**。
    ///
    /// <para>修的是什么：结算"是否还在飞"此前由三个互不知道的字段拼出来
    /// （`_pendingChain` / `_pendingResolve` / `_deferredSorcery`），
    /// 于是出现两类只能靠日志猜的形态：</para>
    ///  · **收尾重复**：同一轮收尾被两次调用各跑一遍（`ProcessQueuedFreePlays` / 快照各发两次）；
    ///  · **换局残留**：上一局的挂起在 `ResetAll` 之后仍然"看起来能续算"，
    ///    旧回包一到就把旧卡续进新局（`_deferredSorcery` / 检视批次此前根本没有随换局清）。
    ///
    /// <para>本类只做**记账与判定**，不驱动任何结算：谁该跑什么仍由 `EffectEngine` / `TurnManager` 决定。
    /// 这样它可以在不碰既有流程的前提下提供"这句话到底算不算数"的依据。</para>
    ///
    /// <para>口径纪律：</para>
    ///  · **取消 ≠ Aborted**：玩家在某个选择窗点取消，按该选择的既定语义处理（不发动 / 走 else 分支），
    ///    整条链通常继续跑完并 `Completed`。只有换局、或链已无法继续才 `Abort`；
    ///  · **终态不可逆**：`Completed` / `Aborted` 之后 `AwaitInput` / `Resume` / `Begin` 一律返回 false，
    ///    这正是"换局后旧回包不得续算"的判据；
    ///  · **同一请求只消费一次**：`Resume(requestId)` 对同一个 `requestId` 第二次返回 false
    ///    （记录在 `DuplicateResumeCount`），重复回包不产生第二次续算；
    ///  · **无请求 ID 的挂起不做去重**（链式挂起走 UI 回调，没有 correlation id）——
    ///    那条路径的幂等由调用方"先清空 `_pendingChain` 再续算"保证。
    /// </summary>
    public sealed class SettlementSession
    {
        private readonly HashSet<string> _consumedRequests = new HashSet<string>();
        private readonly Dictionary<(string SourceUid, string EffectId), int> _secretDuelWinners = new();

        internal void RecordSecretDuelWinner(string sourceUid, string effectId, int winnerId)
        {
            if (!IsTerminal && !string.IsNullOrEmpty(sourceUid) && !string.IsNullOrEmpty(effectId))
                _secretDuelWinners[(sourceUid, effectId)] = winnerId;
        }

        internal bool WonSecretDuelForEffect(string sourceUid, string effectId, int playerId)
            => !IsTerminal && playerId is 1 or 2
                && _secretDuelWinners.TryGetValue((sourceUid, effectId), out int winner)
                && playerId == winner;

        public SettlementSession(long sessionId, int generation)
        {
            SessionId = sessionId;
            Generation = generation;
        }

        /// <summary>会话号（同一局内单调递增；换局不清零，便于区分"上一局第 3 次结算"）。</summary>
        public long SessionId { get; }

        /// <summary>局代次（每次换局 +1）。旧代次的会话一律视为过期。</summary>
        public int Generation { get; }

        public SettlementState State { get; private set; } = SettlementState.Idle;

        /// <summary>当前等的是哪个请求（空＝链式挂起，没有 correlation id）。</summary>
        public string PendingRequestId { get; private set; } = "";

        /// <summary>最近一次被消费的请求号（重复回包判定用）。</summary>
        public string LastConsumedRequestId { get; private set; } = "";

        /// <summary>成功续算次数（不含重复回包）。</summary>
        public int ResumeCount { get; private set; }

        /// <summary>被识别为重复回包而拒绝的次数。</summary>
        public int DuplicateResumeCount { get; private set; }

        /// <summary>收尾执行次数（同一会话可能因多次挂起而多轮，属正常）。</summary>
        public int TailRuns { get; private set; }

        /// <summary>被判定为"同一轮重复收尾"而跳过的次数。</summary>
        public int DuplicateTailCount { get; private set; }

        /// <summary>
        /// 状态世代：每次"进入等待"或"续算"都 +1。
        /// 收尾幂等判据用它——同一世代内第二次收尾＝重复调用，跳过。
        /// </summary>
        public int Epoch { get; private set; }

        /// <summary>终态（Completed / Aborted）。</summary>
        public bool IsTerminal => State == SettlementState.Completed || State == SettlementState.Aborted;

        public string AbortReason { get; private set; } = "";

        /// <summary>开始（Idle→Active）。终态或已在执行 ⇒ false。</summary>
        public bool Begin()
        {
            if (IsTerminal) return false;
            if (State == SettlementState.Active) return false;
            State = SettlementState.Active;
            Epoch++;
            return true;
        }

        /// <summary>
        /// 进入等待（→AwaitingInput）。终态 ⇒ false。
        /// `requestId` 为空表示链式挂起（无 correlation id）。
        /// 返回值只表示"记账是否被接受"，**不**用来拦住挂起本身。
        /// </summary>
        public bool AwaitInput(string requestId)
        {
            if (IsTerminal) return false;
            PendingRequestId = requestId ?? "";
            State = SettlementState.AwaitingInput;
            Epoch++;
            return true;
        }

        /// <summary>
        /// 续算（AwaitingInput→Active）。**同一 requestId 只成功一次**；
        /// 终态或重复回包 ⇒ false，且不改变状态（调用方据此不续算）。
        /// </summary>
        public bool Resume(string requestId)
        {
            if (IsTerminal) return false;
            string id = requestId ?? "";
            if (!string.IsNullOrEmpty(id) && !_consumedRequests.Add(id))
            {
                DuplicateResumeCount++;
                return false;
            }
            if (!string.IsNullOrEmpty(id))
            {
                LastConsumedRequestId = id;
                _consumedRequests.Add(id);
            }
            PendingRequestId = "";
            ResumeCount++;
            State = SettlementState.Active;
            Epoch++;
            return true;
        }

        /// <summary>
        /// 询问"这一轮收尾该不该执行"：同一 `Epoch` 内只放行一次。
        ///
        /// 为什么要这个：收尾（地区赢取 / 解原子锁 / 免费打出 / 下发快照）在同一轮里被调用两次，
        /// 后果是**外部可见的重复**——快照发两次、免费打出排两次。挂起-续算每发生一次 `Epoch` 就会变，
        /// 所以"每轮一次"不会挡住多次挂起的正常链路。
        /// </summary>
        public bool TryBeginTail()
        {
            // 已终态＝这条链早收尾过了（新结算会先 `Begin` 出新会话），再来一次就是重复。
            if (IsTerminal)
            {
                DuplicateTailCount++;
                return false;
            }
            if (_lastTailEpoch == Epoch)
            {
                DuplicateTailCount++;
                return false;
            }
            _lastTailEpoch = Epoch;
            TailRuns++;
            return true;
        }

        private int _lastTailEpoch = -1;

        /// <summary>整条链跑完（终态）。已终态 ⇒ false。</summary>
        public bool Complete()
        {
            if (IsTerminal) return false;
            State = SettlementState.Completed;
            PendingRequestId = "";
            return true;
        }

        /// <summary>放弃整条链（终态）：换局 / 无法继续。已终态 ⇒ false。</summary>
        public bool Abort(string reason)
        {
            if (IsTerminal) return false;
            State = SettlementState.Aborted;
            AbortReason = reason ?? "";
            PendingRequestId = "";
            return true;
        }

        /// <summary>是否属于指定代次（换局后旧会话返回 false）。</summary>
        public bool BelongsTo(int generation) => Generation == generation;

        public override string ToString()
            => $"Settlement#{SessionId}(g{Generation},{State}"
               + (string.IsNullOrEmpty(PendingRequestId) ? "" : $",await={PendingRequestId}")
               + $",resumes={ResumeCount},dup={DuplicateResumeCount},tails={TailRuns}"
               + (string.IsNullOrEmpty(AbortReason) ? "" : $",abort={AbortReason}") + ")";
    }
}
