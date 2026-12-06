using Script.Data.Effects;

namespace Script.Data.Effects.Contracts
{
    /// <summary>
    /// 【S05·ACTION.COMPLETION】动作**实际发生了什么**（不是卡文要求发生什么）。
    ///
    /// 为什么要有这一层：`ThenDependent`（"然后…"/"若你如此做…"）此前只认布尔位
    /// `_priorSegmentFailed`，而"这个位是谁置的、为什么置"完全靠各分支自己记得写。
    /// 结果有两类静默错误：
    ///  · **该置没置**：`Draw` 的几条早退（来源缺失／谁解析为空／无 TurnManager／抓牌被禁止）
    ///    只 `break` 不置位 ⇒ 后段在"什么都没抓"时照常执行；
    ///  · **不该置却置了**：把"确实做成了"的分支也标失败（或反之把失败当成功，见 JC114 的可选牺牲）。
    ///
    /// 本类只做**记账**；是否阻断从属段由
    /// <see cref="ActionOutcomeRules.BlocksDependent"/> 的显式映射决定（**不看数量**：
    /// 数量 0 可能是"做成了但产出为 0"——例如牺牲一张印刷费用 0 的资产，X=0 是合法业务值）。
    /// 映射的唯一宿主在这里，分支里不许再各写一套判断。
    /// </summary>
    public enum ActionOutcomeKind
    {
        /// <summary>还没记录过（新动作序列开始时的缺省）。</summary>
        Unknown = 0,

        /// <summary>按契约做完了（产出数量可能为 0，例如"牺牲一个资产"牺牲了费用 0 的资产）。</summary>
        Completed = 1,

        /// <summary>做了，但产出少于要求（如要抓 3 张只抓到 2 张）。
        /// **阻断**从属段（2026-11-14 用户裁定「不放行」：没做到卡文要求的量，"然后…"就不能当成成立）。</summary>
        PartiallyCompleted = 2,

        /// <summary>该做却没做（来源缺失／已变版／空库且无牌可抓…）。阻断从属段。</summary>
        NotPerformed = 3,

        /// <summary>被规则明确禁止（如"抓牌阶段外不能抓牌"的持续规则）。阻断从属段。</summary>
        Blocked = 4,

        /// <summary>玩家主动取消／选择不做（如可选牺牲选"不牺牲"）。阻断从属段。</summary>
        Cancelled = 5,
    }

    /// <summary>一次动作结算的结果快照（不可变）。</summary>
    public sealed class ActionOutcome
    {
        /// <summary>动作动词。`null` ＝尚未记录（`ActionVerb` 没有 `None`，不为此造枚举值）。</summary>
        public ActionVerb? Verb { get; init; }
        public ActionOutcomeKind Kind { get; init; } = ActionOutcomeKind.Unknown;

        /// <summary>卡文/调用方要求产出的数量；未知时 -1（不是 0）。</summary>
        public int Expected { get; init; } = -1;

        /// <summary>**实际**产出数量（实际抓到的张数／实际牺牲的张数…）。</summary>
        public int Actual { get; init; }

        /// <summary>人读的原因（进日志/诊断；空串表示无需解释）。</summary>
        public string Reason { get; init; } = "";

        /// <summary>本次动作的对象（产出卡／被牺牲的卡）；无单一对象时为 null。</summary>
        public string ObjectUid { get; init; } = "";
        public string ObjectName { get; init; } = "";

        public bool IsKnown => Kind != ActionOutcomeKind.Unknown;

        public override string ToString()
            => $"{(Verb.HasValue ? Verb.Value.ToString() : "-")}:{Kind}(actual={Actual},expected={Expected}"
               + (string.IsNullOrEmpty(Reason) ? "" : $",reason={Reason}")
               + (string.IsNullOrEmpty(ObjectName) ? "" : $",obj={ObjectName}") + ")";
    }

    /// <summary>
    /// 【S05】"这个结果要不要阻断 `ThenDependent` 从属段"的**唯一映射**。
    ///
    /// 纪律：**不按数量判**（`Actual == 0` 不等于失败），只按结果类别判；
    /// 需要按动词特例时在这里加一格并写明出处（哪张卡的卡文/哪条裁定），不要在各分支里各写一套。
    /// </summary>
    public static class ActionOutcomeRules
    {
        public static bool BlocksDependent(ActionOutcomeKind kind) => kind switch
        {
            // 【2026-11-14 用户裁定（原话「不放行」）】子产出少于卡文要求 ⇒ 从属段不执行。
            // 卡文"抓 3 张，然后弃 1 张"的意思是"这 3 张抓到之后再做后段"；少抓了就是"然后"的前提没成立，
            // 旧行为（少抓也照弃）会让玩家在什么都没抓到时照样付出弃牌代价。
            // 注意本格**仍不看数量**：Completed 的 `Actual == 0` 是合法业务值（牺牲费用 0 的资产），不受影响。
            ActionOutcomeKind.PartiallyCompleted => true,
            ActionOutcomeKind.NotPerformed => true,
            ActionOutcomeKind.Blocked => true,
            ActionOutcomeKind.Cancelled => true,
            // Completed 不阻断；Unknown 表示该分支尚未纳入本契约
            //（未迁移即未迁移，不能凭"缺结果"当失败）。
            _ => false,
        };
    }
}
