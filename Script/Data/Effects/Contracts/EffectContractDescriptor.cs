using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Data.Effects.Contracts
{
    /// <summary>
    /// 契约执行阶段。同一契约在不同阶段可以有不同策略，但**判据必须同源**——
    /// 阶段只能改变"用哪个快照求值"，不能各自实现一套合法性。
    ///
    /// <para>
    /// Selection＝候选／投影阶段（还没付钱，只决定"能不能被选中"）；
    /// Activation＝发动资格与支付前门禁（付钱之前最后一次真实校验）；
    /// Resolution＝入栈后的结算期复检（对象可能已变，按既定契约重判或判丢失）。
    /// </para>
    /// </summary>
    public enum ContractStage
    {
        Selection,
        Activation,
        Resolution
    }

    /// <summary>
    /// 实现状态。与"规格状态"正交：Declared 只表示"已登记该契约"，
    /// **不代表任何消费者已正确接入**；Wired 才表示存在实际调用点。
    /// </summary>
    public enum ContractImplementation
    {
        /// <summary>已登记描述，但没有任何消费者接入。</summary>
        Declared,
        /// <summary>至少一个消费者已接入同一判定（见 <see cref="ContractConsumerBinding"/>）。</summary>
        Wired,
        /// <summary>动态调用或无法静态确定，禁止当作"无用户／无影响"。</summary>
        Unknown
    }

    /// <summary>
    /// 契约消费者绑定。`Symbol` 是**持久引用**（类型.方法），文件行号只在生成报告时定位——
    /// 行号会漂移，符号不会。
    /// </summary>
    public sealed class ContractConsumerBinding
    {
        public ContractStage Stage { get; set; }
        public string Symbol { get; set; }
        /// <summary>是否已改为调用契约公共入口。false＝仍走自己的分支（须在 note 写明原因）。</summary>
        public bool Wired { get; set; }
        public string Note { get; set; }

        public ContractConsumerBinding() { }

        public ContractConsumerBinding(ContractStage stage, string symbol, bool wired, string note = null)
        {
            Stage = stage;
            Symbol = symbol;
            Wired = wired;
            Note = note;
        }
    }

    /// <summary>
    /// 一条类型化契约：负责**哪个事实／行为**、语义从哪里来、哪些消费者在什么阶段用它、
    /// 以及**明确不做什么**（<see cref="LegacyBoundary"/>，防止"统一"顺手改掉已有裁定）。
    ///
    /// <para>
    /// 与 JSON 的关系：契约目录是**类型化描述**（本类），不另建 JSON 镜像手工维护。
    /// `规则/*.json` 只放人工裁定与卡级承诺，它们用 contractId 字符串引用这里。
    /// </para>
    /// </summary>
    public sealed class EffectContractDescriptor
    {
        /// <summary>稳定 ID，形如 TARGET.ELIGIBILITY。引用方只用它。</summary>
        public string ContractId { get; set; }
        public int Version { get; set; } = 1;
        /// <summary>语义来源：文档路径＋章节锚点（或正式裁定编号）。</summary>
        public string SemanticsSource { get; set; }
        /// <summary>适用特征选择器（人读）：什么样的能力／动作属于本契约管辖。</summary>
        public string ApplicableSelector { get; set; }
        /// <summary>负责的事实／行为一句话。</summary>
        public string Responsibility { get; set; }
        public List<ContractConsumerBinding> Consumers { get; } = new();
        /// <summary>必要场景 id；与 `规则/卡片验收承诺.json` 的 requiredScenarios 同集合。</summary>
        public List<string> RequiredScenarioIds { get; } = new();

        /// <summary>
        /// 【S11.2】本契约**公共判定入口**的符号集（`类型.方法`，可多条）。
        ///
        /// <para>为什么必须显式声明：`Wired=true` 只说明"有人说它接进来了"，不能说明它**接到哪儿**。
        /// 没有入口符号，"已迁移消费者是否绕过公共判定"就无法机器判定——只能靠人读代码，
        /// 而人读代码正是这批统一改造最容易漏的一步。声明入口后，架构门禁可以核：
        /// 每条 `Wired` 消费者的源文件里必须出现本契约某个已声明符号（或其上游消费者），
        /// 一个都找不到 ⇒ 疑似仍走自己的分支。</para>
        ///
        /// <para>**这是可达性判据，不是语义证明**：符号出现在文件里可能来自注释或相邻方法。
        /// 它挡的是"把 Wired 打开但代码根本没动"，挡不住"接到入口之后又写了一层分叉"。</para>
        /// </summary>
        public List<string> SharedEntrySymbols { get; } = new();

        /// <summary>
        /// 【S10.3】回归套件**过滤器**（子串匹配，大小写不敏感，与 `TestsRunner` 的 `--only` **同语义**：
        /// 命中套件名或该套件下任一用例名即算命中）。
        ///
        /// <para>与 <see cref="RequiredScenarioIds"/> 的分工：场景是"**证据**"（必须由 `[Scenario]` 声明，
        /// 缺了就红）；这里是"**会因本契约变化而要回归的套件**"，其中多数是审计／布局／矩阵类套件，
        /// 它们不承担某条场景的证据责任，但改坏了同样会红。</para>
        ///
        /// <para>**放在契约里而不是工具脚本里**：旧实现把这张表硬编码在 `工具/规则契约.py`
        /// （`CONTRACT_SUITES`），契约改了自己那一行没人提醒；现在它与消费者、场景同处一处，
        /// 并且导出时会**展开成真实套件名**——过滤器命中 0 个套件即判红（旧硬编码里无法发现这种死项）。</para>
        /// </summary>
        public List<string> RelatedSuiteFilters { get; } = new();
        /// <summary>明确不做的事（边界）。统一改造最容易在这里出错，必须逐条写明。</summary>
        public List<string> LegacyBoundary { get; } = new();

        /// <summary>
        /// 实现状态由消费者绑定派生，不允许手写"已接线"。
        /// 无消费者 ⇒ Declared；有消费者但一个都没接 ⇒ Declared；全部接 ⇒ Wired。
        /// </summary>
        public ContractImplementation Implementation
        {
            get
            {
                if (Consumers.Count == 0) return ContractImplementation.Declared;
                if (Consumers.Any(c => c.Wired)) return ContractImplementation.Wired;
                return ContractImplementation.Declared;
            }
        }

        public IEnumerable<ContractConsumerBinding> ConsumersAt(ContractStage stage)
            => Consumers.Where(c => c.Stage == stage);

        public override string ToString() => $"{ContractId} v{Version} ({Implementation})";
    }
}
