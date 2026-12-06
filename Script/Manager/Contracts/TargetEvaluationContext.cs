using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 目标合法性评估的**阶段**。同一份目标声明（`TargetSpec` / `TargetRule`）在不同阶段被问到的问题不同，
    /// 但"这个实例现在还满不满足这份声明"的判定必须只有一处实现（`TargetValidity.Evaluate`）。
    ///
    /// S03（2026-11-14）之前，同一份判定散在四处、口径互不一致：
    ///  · 候选侧 `TargetZonePool.MatchesOne`：大类映射 + `Filter` + `Restrictions`；
    ///  · 激活侧 `ActivateEligibility.IsLegalActivateTarget`：大类映射 + **卡面打出规则** + `Restrictions`（pile 又走另一条）；
    ///  · 结算侧 `TargetValidity.CheckOne`：区域+朝向 + `Restrictions`（**不看 `Filter`**，FIX05 才补）；
    ///  · 权威门禁 `EffectEngine.ActivateAbility`：只在 pile 目标上复用激活侧，其余只查 `Check`。
    /// 结果就是 JC039／JC117（激活能力自身限制被跳过）与 XQ039（pile `Filter` 旁路）。
    /// </summary>
    public enum TargetEvaluationStage
    {
        /// <summary>取目标／列举候选阶段（`TargetZonePool`）。`LocalZone` 由调用方的区域枚举负责。</summary>
        Selection,
        /// <summary>发动／判定可发动阶段（`IsLegalActivateTarget` 及其所有消费者）。</summary>
        Activation,
        /// <summary>结算复检阶段（`TargetValidity.Check`）。"本地区"以入栈快照为基准。</summary>
        Resolution,
    }

    /// <summary>
    /// 一次目标评估所需的**本局上下文**。所有字段都由调用方显式给出，不用进程级静态兜底
    /// （`TargetValidity.PlayerManagerRef` 只在旧入口未传参时兜底）。
    ///
    /// ★ 为什么"来源控制者"与"来源地区"要能和外层 `Source` 不同：
    ///  结算复检时必须用**入栈那一刻**的快照（来源事后被夺控/移走不改变入栈时确定的敌我与本地区关系），
    ///  而取目标/发动阶段用的是来源**当前**的控制者与地区。把两者都放进上下文后，
    ///  `TargetValidity.Check` 就退化成"用快照造上下文再调 Evaluate"的薄适配，不再自己写一套。
    /// </summary>
    public readonly struct TargetEvaluationContext
    {
        public TargetEvaluationStage Stage { get; }
        /// <summary>来源实例（可为 null：纯候选池判定时没有具体来源）。</summary>
        public CardInstance Source { get; }
        /// <summary>敌我判定基准控制者（`Friendly`/`Enemy`/屏障）。-1＝未知，按"不拦"处理。</summary>
        public int SourceControllerId { get; }
        /// <summary>"本地区"比较基准地区槽 id（`ZoneDetailId`）。null/空＝该阶段不判本地区。</summary>
        public string SourceZoneDetailId { get; }
        /// <summary>本局 `PlayerManager`（条件式限制如【心】判定需要）。</summary>
        public PlayerManager PlayerManager { get; }
        /// <summary>是否"被指定为目标"（屏障只拦指定，不拦群体枚举；`MassTargetPool` 传 false）。</summary>
        public bool IsTargeting { get; }

        public TargetEvaluationContext(TargetEvaluationStage stage, CardInstance source, int sourceControllerId,
            string sourceZoneDetailId, PlayerManager pm, bool isTargeting = true)
        {
            Stage = stage;
            Source = source;
            SourceControllerId = sourceControllerId;
            SourceZoneDetailId = sourceZoneDetailId;
            PlayerManager = pm;
            IsTargeting = isTargeting;
        }

        public bool IsResolution => Stage == TargetEvaluationStage.Resolution;

        /// <summary>取目标／候选枚举阶段。`source` 可为 null；`sourceControllerId` 用 `int.MinValue` 表示"取 source 当前的"。</summary>
        public static TargetEvaluationContext Selection(CardInstance source, PlayerManager pm,
            int sourceControllerId = int.MinValue, bool isTargeting = true)
            => new(TargetEvaluationStage.Selection, source,
                sourceControllerId == int.MinValue ? (source?.ControllerId ?? -1) : sourceControllerId,
                source?.ZoneDetailId, pm, isTargeting);

        /// <summary>发动阶段：来源控制者与地区都取**当前**值。</summary>
        public static TargetEvaluationContext Activation(CardInstance source, PlayerManager pm, bool isTargeting = true)
            => Activation(source, pm, int.MinValue, isTargeting);

        /// <summary>
        /// 发动阶段（可显式给控制者）：给的是"这次发动按谁算"的覆盖值，
        /// 缺省仍取来源当前控制者。存在的理由＝夹具/测试要复现"来源与断言控制者不同"的场景，
        /// 不必为了造上下文去改来源实例（那会顺便改掉被测的输入）。
        /// </summary>
        public static TargetEvaluationContext Activation(CardInstance source, PlayerManager pm,
            int sourceControllerId, bool isTargeting = true)
            => new(TargetEvaluationStage.Activation, source,
                sourceControllerId == int.MinValue ? (source?.ControllerId ?? -1) : sourceControllerId,
                source?.ZoneDetailId, pm, isTargeting);

        /// <summary>结算复检阶段：控制者与地区取**入栈快照**（未记录则退回来源当前值，与旧 `Check` 逐字一致）。</summary>
        public static TargetEvaluationContext Resolution(CardInstance source, PlayerManager pm,
            string snapshotZoneDetailId = null, int snapshotControllerId = -1, bool isTargeting = true)
            => new(TargetEvaluationStage.Resolution, source,
                snapshotControllerId >= 0 ? snapshotControllerId : (source?.ControllerId ?? -1),
                snapshotZoneDetailId, pm, isTargeting);

        /// <summary>同一上下文换 `IsTargeting`（屏障判定：群体枚举不算"被指定"）。</summary>
        public TargetEvaluationContext WithTargeting(bool isTargeting)
            => new(Stage, Source, SourceControllerId, SourceZoneDetailId, PlayerManager, isTargeting);
    }
}
