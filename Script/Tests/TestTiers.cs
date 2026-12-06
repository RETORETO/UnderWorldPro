using System;
using System.Collections.Generic;

namespace Script.Tests
{
    /// <summary>
    /// 【测试分层】把"必须全跑"拆成三层，回答"这次改动到底要跑多少"。
    ///
    /// <para>
    /// **背景**：全量 240 套件 / 2197 用例 / 约 12 分钟，且随卡片数量**线性变长**——
    /// 每加一张卡就多一个套件、多几秒。如果"改一行就得跑 12 分钟"是唯一选项，
    /// 实际结果不会是"每次都跑"，而是"慢慢不跑了"。所以必须给出一条**成本与风险匹配**的路径：
    /// </para>
    ///
    /// <list type="number">
    /// <item><b>fast（≈5s）</b>：全库静态门禁 —— 逐卡扫描"效果台账/卡文/决策窗声明/时机接线/构筑限制"
    ///   的审计套件。它们不看运行结果，只看**数据与代码是否对得上**，所以**任何**新增卡都要过，
    ///   而每条只要几十到几百毫秒。见 <see cref="Fast"/>。</item>
    /// <item><b>目标套件</b>：`--only=&lt;卡号&gt;` 跑这张卡自己的行为用例（+ 用
    ///   `.workbuddy/tools/affected-suites.sh 卡号` 找出还有哪些套件引用了它）。</item>
    /// <item><b>分片（≈3min/片）</b>：`--shard=i/4`，四片合起来就是全量，见 <see cref="ShardPlanner"/>。</item>
    /// <item><b>全量（≈12min）</b>：什么时候**必须**跑，见 `制作指南/测试规范.md` §十。</item>
    /// </list>
    ///
    /// <para>
    /// **为什么 fast 里没有"行为套件"**：行为套件必须摆场、走引擎、断言结算，单个几十到几百毫秒，
    /// 200 个加起来就是 10 分钟 —— 那是分片/全量的活。fast 只收"读数据就能判"的门禁，
    /// 这类门禁的特点是**新增卡最容易踩**（漏登记效果、卡文与代码不一致、选项数对不上）。
    /// </para>
    /// </summary>
    public static class TestTiers
    {
        /// <summary>
        /// fast 层选材规则（改这个列表前先读）：
        /// <list type="bullet">
        /// <item>必须是**整库扫描型**静态门禁（遍历所有卡的数据/效果登记），而不是"针对某张卡的行为断言"；</item>
        /// <item>单套件耗时 &lt; 1.5s（重套件放进来就把 5 秒预算吃光了，见 <see cref="FastBudgetMs"/>）；</item>
        /// <item>它红了意味着"新加的这张卡有结构性问题"，而不是"某个旧 bug 还在"。</item>
        /// </list>
        /// </summary>
        public static readonly string[] Fast =
        {
            "EffectSchemaTests",              // 效果数据结构自洽（动作/目标/时机字段合法）
            "EffectDisplayTextTests",         // 每条进堆叠的效果必须有卡文；排序窗/堆叠区文案同源
            "EffectLedgerAuditTests",         // 全卡逐效果台账 ↔ 卡库/实现代码双向对账（防漏卡、虚标）
            "JCEffectSelfAuditTests",         // JC 包：卡文声明的效果 vs 代码注册
            "XQEffectSelfAuditTests",         // XQ 包：同上
            "JCContinuousGrantAuditTests",    // 持续授予类（Static/Continuous 混用导致登记表恒空的那类坑）
            "ContinuousRegistryTests",        // 常驻规则登记表的口径
            "JCCardTextAuditTests",           // 卡面文本格式与术语
            "ChoiceSpecAuditTests",           // 每卡决策窗声明（时机/类型/存活期）与卡数据一致
            "ChoiceSeatAuditTests",           // 决策窗推给谁：选择者≠发动方必须逐条登记理由
            "ChoiceRealCardCoverageTests",    // 登记了决策窗 ⇒ 必须有真实卡驱动用例（防"窗类型根本不对"）
            "ChoicePickOrderAuditTests",      // 只用默认首候选的用例必须补显式候选证据（反下标错位）
            "PickPresentationTests",          // 呈现形态（全 cat-1 / 含 cat-2 …）只能由收敛执行器决定
            "ModalityConsistencyAuditTests",  // "必须/可以" ↔ Forced 的一致性
            "TimingEmitCoverageTests",        // 事件型时机必须有 Emit（防"挂了个永不广播的时机"）
            "CouncilEffectAuditTests",        // 秘社卡：行动行↔选项/目标通道/每局一次/起手数
            "DeckCopyLimitTests",             // 构筑限制：同名≤3 / 唯一≤1 与卡文双向一致
            "CombatParticipationTests",       // "横置＝没参战"的全部消费点（杀伤/JC022/JC072）
            "BugIndexAuditTests",             // BUG 台账里"已修"必须有回归锚点；汇总↔明细一致
            "EngineErrorGateTests",           // 引擎错误门禁自身有效（真 PushError 撞一次）
            "DeathBatchEntryAuditTests",      // 多死亡生产入口（群体伤害/消灭/牺牲、战斗分配）必须接在共享死亡批内
            "ShardPlanTests",                 // 分片是干净划分（不缺不重）
            "TestTierAuditTests",             // 本名单自身与注册表一致、且没超耗时预算（防止这一层悄悄腐化）
            // 【S11.1】契约层：只读人工输入与已导出的生成物，单套件 <1.5s。
            // 红了通常意味着"改了契约/承诺却没重跑 export"，而不是某个旧 bug 还在。
            "RuleManagementSchemaTests",      // 裁定／承诺／契约字段齐全、引用存在、必要场景格式
            "RuleManagementEvidenceTests",    // 产物自洽：注册表↔契约图↔场景绑定↔U02 队列对得上
            "RuleManagementMigrationTests",   // 迁移清单三态与真实索引/受管范围一致（S11.3 的 fast 门禁）
        };

        /// <summary>
        /// fast 层耗时的**比例**预算：整层估算耗时 ÷ 全量实测总耗时。超了就是清单被塞重了。
        /// <para>
        /// 为什么用比例而不是绝对毫秒：权重是按某台机器的一次全量实测刷新的，换台机器就整体漂移。
        /// 2026-12-01 的对照——**同一份名单**，全量 1433s 那轮 fast 为 10691ms（0.75%），
        /// 全量 1937s 那轮 fast 为 16121ms（0.83%）：绝对值涨 51%（被旧预算判红），
        /// 占比只走了 0.08 个百分点。而塞进一个 40 秒的行为套件会让占比直接跳到 2.9%，
        /// 仍是 2% 的一倍半——判据照样抓得住。2% 相对正常 0.8% 留了约 2.4 倍余量，够吃跨机波动。
        /// </para>
        /// </summary>
        public const double FastBudgetRatio = 0.02;

        /// <summary>
        /// fast 层耗时的**兜底**绝对预算（毫秒）：只在权重文件没有 `totalMs` 时使用
        /// （手工小权重文件、或还没跑过全量的新仓库）。正常情况下判据看
        /// <see cref="FastBudgetRatio"/>。
        /// </summary>
        public const int FastBudgetMs = 15000;

        public static readonly string[] Known = { "fast" };

        public static bool IsKnown(string tier)
            => tier != null && Array.IndexOf(Known, tier.ToLowerInvariant()) >= 0;

        /// <summary>取某层的套件名集合（小写 tier 名）。未知层返回 null。</summary>
        public static HashSet<string> SetOf(string tier)
        {
            if (tier == null) return null;
            switch (tier.ToLowerInvariant())
            {
                case "fast": return new HashSet<string>(Fast, StringComparer.Ordinal);
                default: return null;
            }
        }

        /// <summary>给命令行错误提示用：`fast`。</summary>
        public static string DescribeKnown() => string.Join(" / ", Known);
    }
}
