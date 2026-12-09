using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Data.Effects.Contracts
{
    /// <summary>
    /// 公共契约的唯一类型化登记处；接入门禁复用同一来源。
    ///
    /// <para>**这里的 Wired 只能由"真的调用了公共入口"来置 true**，不许因为"测试绿了""字段存在"
    /// 就标成已接线。当前多数消费者仍是 `false`——那不是笔误，是**待迁移清单本身**：
    /// 每批修复把某个消费者改为走公共入口时，同步把对应 <see cref="ContractConsumerBinding.Wired"/>
    /// 打开，并在批次记录里附消费点证据。</para>
    ///
    /// <para>**LegacyBoundary 不是客套话**：统一改造最典型的翻车方式是"顺手把全局默认也改了"
    /// （Tap 完成语义、DiedAnyCharacter 自身、通用 Pay、费用通道默认、来源锁默认、BumpVersion 条件）。
    /// 每条边界都对应一条已批准裁定或既有契约，改动前必须回问。</para>
    /// </summary>
    public static class EffectContractRegistry
    {
        public const string TargetEligibility = "TARGET.ELIGIBILITY";
        public const string FilterCurrentKeyword = "FILTER.CURRENT_KEYWORD";
        public const string ActionCompletion = "ACTION.COMPLETION";
        public const string IdentitySelectedObject = "IDENTITY.SELECTED_OBJECT";
        public const string EventHistoricalFact = "EVENT.HISTORICAL_FACT";
        public const string EventSealedHost = "EVENT.SEALED_HOST";
        public const string SettlementLifecycle = "SETTLEMENT.LIFECYCLE";
        public const string ChoiceProtocol = "CHOICE.PROTOCOL";
        public const string VisibilityAuthorization = "VISIBILITY.AUTHORIZATION";
        public const string CostSharedOneshot = "COST.SHARED_ONESHOT";
        public const string ProductionRegistration = "PRODUCTION.REGISTRATION";
        public const string InherentCardRules = "CARD.INHERENT_RULES";
        public const string CouncilDeckRestriction = "DECK.COUNCIL_RESTRICTION";
        public const string ContinuousLifecycle = "CONTINUOUS.LIFECYCLE";

        private static readonly List<EffectContractDescriptor> _all = Build();

        /// <summary>全部契约（顺序稳定，供生成索引与门禁遍历）。</summary>
        public static IReadOnlyList<EffectContractDescriptor> All => _all;

        public static EffectContractDescriptor Get(string contractId)
            => _all.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.Ordinal));

        public static bool Exists(string contractId) => Get(contractId) != null;

        /// <summary>未注册的 contractId 列表（空＝全部有效）。</summary>
        public static List<string> Unknown(IEnumerable<string> ids)
            => (ids ?? Enumerable.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id) && !Exists(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();

        private static List<EffectContractDescriptor> Build()
        {
            var list = new List<EffectContractDescriptor>();

            list.Add(new EffectContractDescriptor
            {
                ContractId = CouncilDeckRestriction,
                SharedEntrySymbols = { "CardCouncilRestriction.Describe", "GameDeckValidator.Validate", "DeckBuilder.RefreshCopyLimitView",
                    "CouncilCardData.ValidateDeckDetailed", "DeckBuilder.RefreshRestrictionView", "AbilityNodeExporter.ExportCouncilDeckRestrictions" },
                SemanticsSource = "文档/规则书/04_构筑和游戏准备.md；LC018真实卡文【帷幕守望】秘社限定；CouncilCardData.Organization",
                ApplicableSelector = "玩家卡的秘社组织限定，或真实秘社资源上的构筑限制",
                Responsibility = "按卡级组织限定和秘社构筑规则校验牌组；界面与服务端按实际牌张数使用同一限制，导出保留真实规则字段",
                LegacyBoundary = { "空声明不增加限制", "不以IsUnique、卡名或秘社颜色白名单代替卡级组织限定" },
                RequiredScenarioIds = { "SCN-LC018-ADMISSION-COUNCIL-DECK-LIMIT", "SCN-LC-FIX-COUNCIL-POSITIVE",
                    "SCN-CONTRACT-COUNCIL-DECK-RESTRICTION-EXPORT", "SCN-MSLC05-DECK-RESTRICTION", "SCN-MSWM03-DECK-NONBLACK-LIMIT" },
                RelatedSuiteFilters = { "LcFixBoundaryTests", "LcAdmissionCoverageTests", "DeckCopyLimitTests", "LobbyFlowTests", "DeckBuilderSmokeTests",
                    "P5CouncilRestrictionTests", "MswmCouncilTests", "RuleManagementExportTests" },
                Consumers =
                {
                    new(ContractStage.Selection, "DeckBuilder.RefreshCopyLimitView", true, "实时构筑提示与保存违规提示"),
                    new(ContractStage.Activation, "GameDeckValidator.Validate", true, "选卡组、准备、开始对局的既有权威校验入口"),
                    new(ContractStage.Selection, "CouncilCardData.CanBeInitialCouncil", true, "构筑与对局装配只接受合法的初始秘社"),
                    new(ContractStage.Selection, "CouncilRestriction.MatchesFilter", true, "按模板精确匹配构筑限制所需的副名"),
                    new(ContractStage.Selection, "DeckBuilder.RefreshRestrictionView", true, "按份数展开牌组并显示白名单或数量限制"),
                    new(ContractStage.Activation, "CouncilCardData.ValidateDeckDetailed", true, "在房间入口返回未满足的构筑限制"),
                    new(ContractStage.Selection, "AbilityNodeExporter.ExportCouncilDeckRestrictions", true, "真实限制进入卡级承诺与变更审计"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = InherentCardRules,
                SharedEntrySymbols = { "CardInstance.HasActiveKeyword", "PlayerCardData.CannotBePlayedNormally",
                    "PathRule.EnforceOnEntry", "DeckCopyLimit.Describe", "UniqueRule.EnforceOnEntry",
                    // 【JZ-F05·2026-11-24】指示物身份与离场生命周期：与独有身份／道途上限同一层——
                    // 都是"这张卡本身是什么"带来的规则，在进出场时由规则收敛，不是某张卡的效果
                    "TokenLifecycleRule.ShouldVanishOnMove", "TokenLifecycleRule.ShouldVanishOnVersionChange" },
                SemanticsSource = "制作指南/卡文落地十问.md；规则书2.6、17.5独有身份；XQ真实卡前缀与卡级限制",
                ApplicableSelector = "真实卡固有词条的当前查询、道途/独有身份操控上限、禁止通常打出和构筑张数限制",
                Responsibility = "逐个兑现固有规则的实际消费；数字词条按属性及战斗消费者验收，不误作关键词集合",
                LegacyBoundary = { "不重定义印刷与当前关键词的区别", "不改变道途规则性牺牲与构筑上限的既有裁定" },
                RequiredScenarioIds = { "SCN-XQ-ADMISSION-KW-RUNTIME", "SCN-XQ013-ADMISSION-PATH", "SCN-XQ052-ADMISSION-DECK",
                    // 【JZ-F05·2026-11-24】指示物（角色／附属／独立指示物）**实际离开在场区位**即移出游戏；
                    // 【2026-11-25 用户口径】判据提升为"**版本号一变就消失**（含翻面）"——
                    // 挂 `CardInstance.AdvanceVersion` 唯一钩子后，翻面/转变/封印/结附/场内换区全覆盖
                    "SCN-TOKEN-LEAVES-PLAY-VANISHES", "SCN-TOKEN-TYPE-MATRIX",
                    "SCN-TOKEN-VERSION-CHANGE-VANISHES",
                    // 【B3-3 词条族·2026-11-26】按用户口径「先按词条族批量接」：九族一次收口，
                    // 每族的验收都是**三层**（模板声明／实例登记／消费点行为），不只是字段断言
                    "SCN-KWFAM-NONASSET", "SCN-KWFAM-PUBLIC", "SCN-KWFAM-LEADER", "SCN-KWFAM-SPIRIT",
                    "SCN-KWFAM-BARRIER", "SCN-KWFAM-CONFUSION", "SCN-KWFAM-GUARD", "SCN-KWFAM-SLOW",
                    "SCN-KWFAM-FAMOUS", "SCN-WM085-REAL-DUEL-PRINTED-BONUS", "SCN-JZ062-FORCED-MOVE-REFUSED",
                    "SCN-WM-S04-FAMOUS-EFFECT-CAUSE-POSITIVE", "SCN-WM-S04-FAMOUS-EXPLICIT-ENTRY-CAUSE",
                    "SCN-WM-S04-FAMOUS-NON-EFFECT-CAUSE-NEGATIVE", "SCN-WM-S04-FAMOUS-DISCARD-COST",
                    "SCN-WM095-WM004-XQ041-DISCARD-COST-FAMOUS",
                    "SCN-WM033-FAMOUS-AFTER-JZ050-SEARCH-REPLY",
                    "SCN-JZ-AREA-ATTACHMENT-COVERT-MARKER", "SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL" },
                RelatedSuiteFilters = { "XqAdmissionCoverageTests", "DeckCopyLimitTests", "P3PathUniquenessTests",
                    "P5VictoryAndUniqueTests", "LcFeedback", "WmAdmissionCoverage", "TokenLifecycle" },
                Consumers =
                {
                    new(ContractStage.Selection, "CardInstance.HasActiveKeyword", true, "当前查询先消费压制层，再查询运行期及无条件固有声明"),
                    new(ContractStage.Selection, "FamousKeywordRule", false, "传闻读取实际入墓事件的迁移前来源区，接受效果造成和牌效弃牌代价，排除规则弃牌"),
                    new(ContractStage.Selection, "PlayerCardData.HasUnconditionalInherentKeyword", true, "模板回退只读无条件自身词条；光环受益者由实际授予确定"),
                    new(ContractStage.Activation, "SlowKeywordRule.ApplyOnEntry", true, "进场读取此刻有效迟缓，包括实际光环授予与关键词压制"),
                    new(ContractStage.Selection, "CardInstance.HasPublicKeyword", true, "暗藏派遣、投影及打出事件共用当前公开判据"),
                    new(ContractStage.Activation, "CardManager.IsCovertOnFieldForPaidReveal", true,
                        "地区双类别暗藏者和普通暗藏者共用付费现身来源资格；公开依旧限制手牌派遣"),
                    new(ContractStage.Selection, "InherentKeywordRule.HasCouncilGatedPublic", true, "条件公开读取相应实例控制者的秘社标志"),
                    new(ContractStage.Selection, "CouncilMarks.MeetsPrerequisite", true, "秘社标志前提由规则判定及公开资格共用"),
                    new(ContractStage.Activation, "TurnManager.PlayCard", true, "通常打出消费 CannotBePlayedNormally"),
                    new(ContractStage.Resolution, "AreaManager.ResolveAreaWon", true, "地区和其毁灭标志一起进入计分区后触发胜利检查"),
                    new(ContractStage.Activation, "PathRule.EnforceOnEntry", true, "进入场上后按当前实际操控的道途执行上限"),
                    new(ContractStage.Selection, "DeckCopyLimit.Describe", true, "构筑时消费真实资源的不限张数声明"),
                    new(ContractStage.Activation, "UniqueRule.EnforceOnEntry", true,
                        "独有身份按当前控制者收敛；进场、现身、结附及真实夺控落点共用此入口，移动中间态不另造进场"),
                    new(ContractStage.Resolution, "ConfusionEntryRule.HasConfusion", true,
                        "进场与现身按压制、运行授予和印刷授予当前前提判定；暗藏派遣不消费混乱"),
                    new(ContractStage.Selection, "TokenLifecycleRule.IsToken", true,
                        "JZ-F05：指示物身份的**唯一判据**（UID 前缀 `TK` 或模板在 `PlayerCards/TK/`，形态转换后基础模板仍算）；"
                        + "不用 `CardCategory.Token` 位——TK007/TK011 该位为 0，且既有夹具把它当「杂项类别」借用"),
                    new(ContractStage.Resolution, "ZoneManager.VanishTokenIfLeavingPlay", true,
                        "JZ-F05：指示物**离开在场区位**的改写点——`MoveToHand/Graveyard/Asset/Score/Council/Deck` 首行调用"
                        + "（判定在 `TokenLifecycleRule.ShouldVanishOnMove`）"),
                    new(ContractStage.Resolution, "ZoneManager.VanishTokenOnVersionChange", true,
                        "2026-11-25：**版本号一变就消失**的执行体（翻面／转变／被封印／结附／场内换区）——"
                        + "由 `CardInstance.AdvanceVersion` 的唯一后置钩子触发；判据读"
                        + "`ZoneBeforeVersionChange`（变化前在场上），避免把'刚进场的指示物'误判成在场变版号"),
                    new(ContractStage.Activation, "ZoneManager.VanishToken", true,
                        "2026-11-25：消失动作的唯一实现（离场广播 → `MoveToExiled`），"
                        + "三条入口共用：离场改写／版本号钩子／`TurnManager.SealCard` 把指示物当封印牌用掉"),
                    new(ContractStage.Selection, "CardArtPath.ForPlayerForm", true,
                        "JZ-F06：卡图路径按**当前形态身份**解析——本面资源缺失时回落该双面卡的基础面；"
                        + "读的是 `PlayerCardData`（形态模板）本身，与独有身份/指示物身份同层："
                        + "「这张牌现在是什么」决定它长什么样，实时刷新／放大预览／重连恢复共用同一路径"),
                },
            });
            list.Add(new EffectContractDescriptor
            {
                ContractId = ContinuousLifecycle,
                SharedEntrySymbols = { "EffectEngine.RegisterPersistent", "EffectEngine.ReapplyPersistentIconRewrites",
                    "ZoneManager.MoveToHand", "ZoneManager.RemoveFromAllZones", "EffectEngine.ReevaluatePrereqs" },
                SemanticsSource = "制作指南/卡文落地十问.md；XQ 持续改写／光环真实来源生命周期验收",
                ApplicableSelector = "光环、图标与子类别持续改写、持续能力封锁及其来源离场撤销",
                Responsibility = "来源与宿主限定必须落实到当前实例；失活后撤销，不把注册声明视为行为通过",
                LegacyBoundary = { "不重定义 IconLoss 或 IconRewrite 的共享筛选与读侧语义", "不改变旧光环字段的印刷／当前语义" },
                RequiredScenarioIds = { "SCN-XQ013-ADMISSION-ICON-LIFECYCLE", "SCN-XQ015-ADMISSION-SUBTYPE-LIFECYCLE",
                    // 【SYS-05b】地区毁灭状态变化 ⇒ 持续前提（若位于已毁灭的地区…）即时重算／撤销
                    "SCN-SYS05-AREA-DESTROY-RECOMPUTE",
                    // 【JZ-F06·2026-11-24】JZ065「封印着三张或更多牌时转变」是局面触发：封印落地即记待评估，
                    // 由最近安全提交点（含 PM 指令）收集一次
                    "SCN-JZ065-SEAL-THRESHOLD-TRANSFORM",
                    // 【B3-2·2026-11-26·条件授予】有条件词条必须「前提不成立不生效／成立即生效／撤销即失效」；
                    // 图标与静止规则类的条件授予另由声明用例钉前提种类与卡文口径。
                    "SCN-SYS03-GRANT-PREREQ-TOGGLE", "SCN-SYS03-GRANT-DECLARED",
                    "SCN-WM050-BOUNDARY-39D7485800", "SCN-WM078-BOUNDARY-B882EA80E2", "SCN-WM002-BOUNDARY-BB3EE19AD3",
                    "SCN-WM090-DUEL-PRINTED-AND-LIVE-BONUS",
                    "SCN-XG015-WATER-FINAL-LAYER-SEVEN-ICONS" },
                RelatedSuiteFilters = { "XqAdmissionCoverageTests", "XQCardBatchH2Tests", "DestructionMarkTests",
                    "Jz065SealThreshold" },
                Consumers =
                {
                    new(ContractStage.Resolution, "CardManager.ReevaluateMarkerPrerequisites", true,
                        "地区卡牌标志或秘社标志增减后重算两席持续前提，伤害入口实际造成的非致死创伤也接入"),
                    new(ContractStage.Resolution, "ZoneManager.MoveToHand", true, "登记显式在手牌生效的持续效果"),
                    new(ContractStage.Resolution, "EffectEngine.PersistentDuelBonus", true,
                        "只读取生效中的持续计分修正，排除暗藏和文本空白来源"),
                    new(ContractStage.Resolution, "ZoneManager.RemoveFromAllZones", true, "移出手牌时撤销持续效果记录"),
                    new(ContractStage.Resolution, "AreaStatsCalculator.SumPlayerValue", true,
                        "按本次对抗已确认的选择计入当前黑刀与适用的先手白刀，保持普通地区统计不变"),
                    new(ContractStage.Resolution, "EffectEngine.RegisterPersistent", true,
                        "真实卡进场注册持续声明；来源变化经既有持续重算路径更新，卡侧测试验实际结果与撤销"),
                    new(ContractStage.Resolution, "CardInstance.ApplyIconRewrites", true,
                        "转换和倍增按生效顺序依次读取前一条的产出；创伤从最终防御扣除"),
                    new(ContractStage.Resolution, "AreaManager.AddDestroyMark → OnMarksChanged → EffectEngine.ReevaluatePrereqs", true,
                        "SYS-05b：毁灭标志的**唯一写点**经 `OnMarksChanged`（装配层订阅）重算持续前提 ⇒ "
                        + "不依赖哪个动词放的标志，任何入口都即时生效/撤销"),
                    new(ContractStage.Resolution, "TurnManager.SealCard／SealCardToArea → MarkStateTriggersPending", true,
                        "JZ-F06：封印成功后记「局面待评估」，由最近安全提交点（原子边界／链完成／PM 指令）"
                        + "收集一次；PM `seal`/`sealarea` 与生产操作共用同一出口"),
                    new(ContractStage.Activation, "KeywordEffects.Public", false,
                        "2026-11-25：`KeywordEffects` 是卡面关键词／标志的**唯一工厂**（`Public()`＝手牌区持续授予，"
                        + "`Marker()`＝进场强制放标志）。改这个文件会同时影响所有引用它的卡，"
                        + "故按 consumer 登记，让影响面能派到本契约而不是落成 `UnknownMapping`；"
                        + "具体行为仍由各卡自己的承诺与场景验收"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = ProductionRegistration,
                SharedEntrySymbols = { "CardEffectFactory.Register", "CardEffectFactory.EnsureEffects", "AllEffects.RegisterAll" },
                SemanticsSource = "文档/设计/新增卡效果工作强制接入门禁方案-2026-11-18.md §3、§4",
                ApplicableSelector = "玩家卡真实资源的生产注册、装配及制作归属发现",
                Responsibility = "真实注册构建器是效果装配及归属的来源；只读导出不得改变装配行为",
                LegacyBoundary = { "不改变重复注册以最新覆盖的行为", "不改变 EnsureEffects 的幂等和未注册不置注入标记的行为" },
                RequiredScenarioIds = { "SCN-CONTRACT-PRODUCTION-REGISTRATION" },
                RelatedSuiteFilters = { "RuleManagementExportTests", "P4OnlineActivationTests" },
                Consumers =
                {
                    new(ContractStage.Activation, "CardEffectFactory.EnsureEffects", true, "运行时装配入口；RegistrationOwner 只读实际委托，不维护第二份注册表"),
                    new(ContractStage.Activation, "JZEffects.RegisterAll", true, "集中调用 JZ 实际卡脚本的生产注册入口"),
                    new(ContractStage.Activation, "WMEffects.RegisterAll", true, "集中调用 WM 实际卡脚本的生产注册入口"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = TargetEligibility,
                SharedEntrySymbols =
                {
                    "TargetValidity.Evaluate",
                    "ActivateEligibility.IsLegalActivateTarget",
                    "EffectEngine.IsAttachmentBlocked",
                },
                SemanticsSource = "文档/进度与核查/JC全范围最新版十问复核与修复清单-2026-11-14.md §二 J01；XQ…清单 §二 Q03",
                ApplicableSelector = "任何带 TargetSpec／TargetRule 的目标选取（卡／地区／玩家／pile）",
                Responsibility = "按正确 TargetSpec／TargetRule 求目标合法性并给出拒绝理由",
                LegacyBoundary =
                {
                    "不把选择时与结算时规则一律判同：阶段只换快照，判据同源",
                    "不改争夺区目标路径已有的自然语言特例（`TargetValidity.MatchesPileFilter` 内既有分支）",
                    "不把自然语言 Filter 全局丢给结构化解析器",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-TARGET-STAGE-PARITY", "SCN-CONTRACT-MODE-TARGET-SOURCE", "SCN-CQ020-4-MODE-EYE",
                    "SCN-CQ020-4-MODE-BLADE", "SCN-CQ020-4-MODE-STAR",
                    "SCN-JZ006-AREA-ATTACHED-CHARACTER", "SCN-JZ073-AREA-ATTACHED-BARRIER",
                    "SCN-JZ073-ACTIVATION-AREA-SNAPSHOT", "SCN-JZ006-COVERT-AREA-ATTACHMENT",
                    "SCN-JZ-AREA-ATTACHMENT-COVERT-MARKER", "SCN-JC063-LATENT-ATTACHED-CHARACTER",
                    "SCN-JZ026-LOWEST-COST-DUAL-ROLE", "SCN-JZ061-SEARCH-ROLE-AND-EXACT-NAME",
                    "SCN-WM043-BOUNDARY-E80C87AD30", "SCN-WM009-BOUNDARY-B21B864BD0" },
                // 【S10.3】旧 `工具/规则契约.py:CONTRACT_SUITES` 的同一批过滤器，搬到契约旁边
                RelatedSuiteFilters = { "TargetLoss", "CompositeTarget", "ActivationAreaTarget", "LcFeedback", "WmAdmissionCoverage" },
                Consumers =
                {
                    new(ContractStage.Selection, "TurnManager.GetTargetUidsForSpec", true,
                        "按同一 TargetSpec 的 Kind 与 KindAlt 并入角色和暗藏者，复用同一限制条件"),
                    new(ContractStage.Selection, "TurnManager.AppendAreaZoneCandidates", true,
                        "按已注册地区枚举角色和暗藏者，包括争夺区为空但有角色资格附属的地区"),
                    new(ContractStage.Selection, "TargetZonePool", true, "S03：`MatchesOne` 已改调 `TargetValidity.Evaluate`（取目标阶段），不再自带一套大类/Filter/限制"),
                    new(ContractStage.Selection, "TargetRule.Restrictions", false,
                        "声明层提供共享筛选规则；候选和结算分别通过 TargetValidity 消费"),
                    new(ContractStage.Selection, "LegalityProjection", true, "薄适配：只调 `IsLegalActivateTarget`，无独立判定"),
                    new(ContractStage.Selection, "MassTargetPool.Collect", true,
                        "群体候选按声明范围扫描争夺区。明确指定附属或角色时，也扫描附属区并按共享类别资格筛选。"),
                    new(ContractStage.Selection, "ArenaOl.OnLocalHandCardDragEnded", false,
                        "上游打出级初选：消费OptionalPlayAreaTarget/PlayAreaSubCategory；服务端复检保留，并非TargetValidity.Evaluate的直调迁移"),
                    new(ContractStage.Selection, "GodotIntentRouter", true, "薄适配：只调 `IsLegalActivateTarget`，无独立判定"),
                    new(ContractStage.Activation, "ActivateEligibility.IsLegalActivateTarget", true, "S03：＝`Evaluate(Activation)` 的薄适配；J01 的 `return !hasMatchingRule` 旁路与「打出规则当激活约束」已删"),
                    new(ContractStage.Activation, "EffectEngine.ActivateAbility（代价前门禁）", true, "S03：调用面从 pile 目标扩到全部需选目标的激活能力（`HasModes` 时仍留给结算期按选定模式复检）"),
                    new(ContractStage.Activation, "TurnManager.PlayCard", false, "打出路径走 `CardManager.IsLegalPlayTarget`（打出规则自己的入口）；S03 只统一「目标合法性」，未并入打出流程"),
                    new(ContractStage.Selection, "CardManager.IsLegalPlayTarget", true, "打出候选使用共用结附禁令，客户端回退也复用此入口"),
                    new(ContractStage.Resolution, "ZoneManager.AttachAndRegister", true, "实际结附落地复检共用结附禁令"),
                    new(ContractStage.Resolution, "ZoneManager.LatentAttachedCharacter", true,
                        "角色资格的卡结附于另一角色时，潜伏会解除结附并进入同地区争夺区"),
                    new(ContractStage.Resolution, "PMCommandManager.ExecuteAttach", true, "调试结附在宿主拒绝时返回失败"),
                    new(ContractStage.Resolution, "TurnManager.ResolveTriggerTargetCard", true, "沿选定模式保留动作的作用对象"),
                    new(ContractStage.Resolution, "EffectData.TargetFor", true, "区分模式继承与显式无目标"),
                    new(ContractStage.Resolution, "TargetValidity.Check", true, "S03：＝`Evaluate(Resolution)` 的薄适配（用入栈快照造上下文）"),
                    new(ContractStage.Resolution, "CardManager.IsFaceUpAreaCharacter", true,
                        "地区全体效果按场上角色资格处理双类别附属；暗藏与纯附属另按各效果约定处理"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveRandomLowestCost", true,
                        "地区最低印刷费用从具有在场角色资格的敌方候选取，排除暗藏者和纯附属"),
                    new(ContractStage.Selection, "PlayerManager.CountCouncilMarks", true, "动态印刷费用上限查询来源方秘社实时标志数"),
                    new(ContractStage.Resolution, "TargetValidity.MatchesPileFilter", true, "FIX05 起结算期 pile 目标走结构化 Filter 判定"),
                    new(ContractStage.Selection, "DeckSearchFilter.Matches", false, "提供牌堆匹配的底层筛选，副名按印刷字段精确匹配"),
                    new(ContractStage.Resolution, "EffectEngine.ValidateTargetAtResolve", false, "仍保留「版本号 + 大类复检」（大类已换成 `TargetValidity.KindAccepts`）：此处若用实时控制者做属性复检，会误杀「来源被夺控」的合法效果"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = FilterCurrentKeyword,
                SharedEntrySymbols =
                {
                    "CardInstance.HasActiveKeyword",
                },
                SemanticsSource = "JC…清单 §二 J04；XQ…清单 §二 Q06",
                ApplicableSelector = "任何按『当前具有 X 关键词』筛选的光环／触发／条件",
                Responsibility = "当前有效关键词（尊重压制与失活层），与印刷关键词查询分离",
                LegacyBoundary =
                {
                    "不用同名子类别代替关键词",
                    "不把牌库／手牌的印刷关键词检索改为当前查询",
                    "不全局重定义 HasKeyword 的印刷语义",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-KEYWORD-SUPPRESSED" },
                // 【S10.3】旧表只有 RuleManagementKeywordTests（已由场景绑定覆盖）；
                // 补的是"压制/失去关键词"的既有审计套件——改关键词判定它们同样会红。
                RelatedSuiteFilters = { "Suppress" },
                Consumers =
                {
                    new(ContractStage.Selection, "EffectEngine.IsAuraTargetEligible", true, "S04：关键词筛选改调 `HasActiveKeyword`（压制 ∪ 运行期 ∪ 印刷固有），J04/Q06 的账本 OR 模板旁路已删"),
                    new(ContractStage.Selection, "TargetValidity.CheckRestrictions", true, "正向与否定关键词限制均读取实例的当前有效关键词"),
                    new(ContractStage.Selection, "EffectEngine.CharactersInAttachedAreaWithKeyword", false, "S04 核过：现卡池无生产差异（失去=Revoke+Suppress，账本已清；无光环授予/禁止获得「灵体」的来源）⇒ 已测分支不动，待有来源时按改动纪律报批"),
                    new(ContractStage.Resolution, "CardInstance.HasActiveKeyword", true, "实体层唯一入口（先查 IsKeywordSuppressed），S04 起光环与 XQ043 均改用"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = ActionCompletion,
                SharedEntrySymbols =
                {
                    "EffectEngine.RecordActionOutcome",
                    "ActionOutcomeRules.BlocksDependent",
                    "EffectEngine.PayCounterCost",
                    "EffectEngine.GetCardCostCandidates", "EffectEngine.PayCardCost", "CurbRule.ResolveAsync",
                },
                SemanticsSource = "JC…清单 §二 J02/J03；XQ…清单 §二 Q05/Q07",
                ApplicableSelector = "任何可失败的动作（Draw／Sacrifice／Discard／移动…）与其 ThenDependent 后段",
                Responsibility = "动作实际完成／失败及向从属段的传导",
                LegacyBoundary =
                {
                    "不把所有空候选判失败",
                    "不改 R02（已横置再横置也算完成）",
                    "不简单依据『实际数量少于要求』改全局胜负规则",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-ACTION-FAILURE-PROPAGATION",
                    // 【SYS-04】显式对象丢失 ⇒ 不执行且不回落到来源；未声明对象的默认值不变
                    "SCN-SYS04-PLACECOUNTER-NO-FALLBACK",
                    // 【JZ-F07·2026-11-24】「选定牺牲对象」不足以证明牺牲成立：空候选／窗口期失效 ⇒ 从属段不执行
                    "SCN-JZ034-SACRIFICE-REQUIRED",
                    // 【JZ-F08·2026-11-24】牌库底**置入手牌**（`不计抓牌`）与实际抓牌的分类入口
                    "SCN-JZ064-BOTTOM-PLACE-NOT-DRAW", "SCN-JZ066-REAL-DRAW-LIMIT",
                    "SCN-JZ023-UNCOVERED-ROLE-VERSION", "SCN-JZ006-EMPTY-OR-TOKEN-BOUNCE",
                    "SCN-JZ006-PARTIAL-BOUNCE-BLOCKS-CLEAR", "SCN-JZ035-PARTIAL-SACRIFICE-BLOCKS-RETURN",
                    "SCN-WM097-BOUNDARY-D40C9650EC", "SCN-WM034-BOUNDARY-D0F670EC36",
                    "SCN-WM063-BOUNDARY-B9F15E1300", "SCN-WM063-BOUNDARY-BE9607561E", "SCN-WM063-BOUNDARY-867D17D0E3",
                    "SCN-WM-S06-CURB-ACTIVE-INCOMPLETE-REJECTED", "SCN-CURB-ACTIVE-INVALID-REJECTED" },
                // 【S10.3】"动作完成/失效"的其余既有回归面（旧表漏了，改判定它们会红）
                RelatedSuiteFilters = { "ActionOutcome", "WmAdmissionCoverage", "P3TargetZone", "BtSourceLockRepro" },
                Consumers =
                {
                    new(ContractStage.Resolution, "EffectEngine.ResolveMoveAllCounters", true,
                        "实时标志搬移支持明确指定一种标志，未指定时沿用原整组搬移"),
                    new(ContractStage.Resolution, "CurbRule.ResolveAsync", true,
                        "按入栈效果控制者解析遏制对象，再由被遏制者选择移除哪些标志"),
                    new(ContractStage.Resolution, "EffectEngine.RecordActionOutcome", true, "S05：扩出结果类别（Completed／PartiallyCompleted／NotPerformed／Blocked／Cancelled）＋期望/实际/原因/对象；未纳入契约的动词显式留 null"),
                    new(ContractStage.Resolution, "EffectAction.Verb", false,
                        "声明层选择动作及从属关系；由 EffectEngine 执行动作并记录实际结果"),
                    new(ContractStage.Resolution, "EffectEngine.MarkActionIneffective", true, "S05：三参版区分 NotPerformed／Blocked／Cancelled，均经 `ActionOutcomeRules` 阻断从属段"),
                    new(ContractStage.Resolution, "EffectEngine（PlaceCounter 显式对象）", true,
                        "SYS-04：对象写 `目标` 而结算时目标为空 ⇒ NotPerformed（绝不 `target ?? source` 落到来源）；"
                        + "只有**未声明**对象才取缺省 `自身`；触发卡已有入栈版本锁时，失配阻断从属段"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveBounceAreaAndClearMarkers", true,
                        "群体回手必须全数完成才清除地区标志，合法空集与指示物按规则消失均计入完成"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveSacrificeAndReturnGroup", true,
                        "先按死亡收口确认所有牺牲成功，再复核实际入墓的卡和版本以返回原地区"),
                    new(ContractStage.Resolution, "EffectEngine.ResolvePlaceCountersFromDeath", true,
                        "从当前死亡事件的不可变事实读取标志种类与数量，逐类通过标志放置入口"),
                    new(ContractStage.Resolution, "EffectEngine.ChooseAttachmentDestinationAsync", true, "选定合法宿主后核验附属和宿主的版本，完成结附后登记结果"),
                    new(ContractStage.Resolution, "EffectEngine.DestroyLowestCostCharacterAsync", true, "并列最低时只允许从实际候选中选一张，消灭后登记结果"),
                    new(ContractStage.Resolution, "EffectEngine.Draw", true, "S05：不再丢弃回执——禁抓记 Blocked 并阻断从属段；牌库不足记 PartiallyCompleted 与真实张数（2026-11-14 用户裁定「不放行」⇒ 同样阻断从属段；不改 15.6 判负口径）"),
                    new(ContractStage.Resolution, "EffectEngine.SacrificeSelfOptional", true, "S05·J02：消费 `ResolveDeath` 返回值——被防止/已离场记 NotPerformed，`若你如此做` 后段不执行"),
                    new(ContractStage.Resolution, "TurnManager.DrawCardsForPlayer", true, "S05：void → int（返回实际张数）；未纳入：DrawTo／DrawFromBottom 等其它取牌点仍不回报结果"),
                    new(ContractStage.Resolution, "TurnManager.DrawCardsForPlayerAsync", true,
                        "抓牌执行前先询问已声明的替代选项。发生实际抓牌时进入统一抓牌门禁和本回合略过处理，返回实际抓取张数。"),
                    new(ContractStage.Resolution, "EffectEngine.CollectSacrificePicks/LandSacrifice（RequireActualSacrifice）", true,
                        "JZ-F07：声明「牺牲实际成功才继续」时会话**落地计数**；空候选／窗口期被搬走／取消／非法回包一律 "
                        + "`MarkActionIneffective` ⇒ 阻断 `ThenDependent`（选择记录本身不算完成）"),
                    new(ContractStage.Resolution, "EffectEngine.DrawFromBottom（Args「不计抓牌」）", true,
                        "JZ-F08：牌库底**置于手中**声明为非抓牌，不被 JZ066 类「非抓牌步骤的抓牌」限制拦截；"
                        + "仍照常返回实际取到的张数"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = IdentitySelectedObject,
                SharedEntrySymbols =
                {
                    "EffectEngine.RequireSourceVersionUnchanged",
                    "LockedCardRef.Check",
                },
                SemanticsSource = "JC…清单 §二 J07；XQ…清单 §二 Q08",
                ApplicableSelector = "明确作用于『自身／本卡／该角色』的延后动作（入栈后仍会生效的那类）",
                Responsibility = "待处理对象身份跨入栈／挂起保持（UID＋版本＋锁定点）",
                LegacyBoundary =
                {
                    "不默认把全部来源都锁住",
                    "不扩大 BumpVersion 的触发条件",
                    "不因动作使对象合法迁区就反过来否定已完成动作（XQ009 现身后潜伏）",
                    "不退还已付费用、不取消独立后段",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-IDENTITY-STALE", "SCN-CONTRACT-TRANSFORM-COUNTERS",
                    "SCN-JZ023-UNCOVERED-ROLE-VERSION", "SCN-WM085-BOUNDARY-490B021703" },
                RelatedSuiteFilters = { "SourceLock" },
                Consumers =
                {
                    new(ContractStage.Activation, "TurnManager.PlayWithExtraCostAsync", true,
                        "多重牺牲的选择回包须与开窗时的候选版本匹配，失配发生在支付与入栈之前"),
                    new(ContractStage.Resolution, "EffectEngine.RequireSourceVersionUnchanged", true, "S06：动作级来源版本检查已存在，J07／Q08 的 16 张卡已逐动作声明"),
                    new(ContractStage.Resolution, "StackEffectInstance.SourceVersion", true, "入栈已保存来源版本"),
                    new(ContractStage.Resolution, "CardInstance.RefreshAfterTemplateChange", true, "转变和转回保留所有标志"),
                    new(ContractStage.Resolution, "CardManager.TransformCard", true, "卡面转变入口保留标志及原有版本口径"),
                    new(ContractStage.Resolution, "Contracts.LockedCardRef", true, "S06：类型化引用锁（UID＋选定版本＋用途＋锁定点），三种失败可区分"),
                    new(ContractStage.Selection, "CardManager.GetInstance", true, "S10.3：按 UID 取活实例的唯一入口——选中对象之后它就是『这个 UID 还指谁』的判据（取不到＝对象已不存在）"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = EventHistoricalFact,
                SharedEntrySymbols =
                {
                    "CardInstance.ControllerAtDeathOrNow",
                    "CardInstance.SnapshotKeywordFactsAtDeath",
                    "ZoneManager.ResolveFaceDownFlip",
                    // 【SYS-01 补项·2026-11-24】"一组同时死亡"的离场前事实（同批监听资格的唯一来源）
                    "DeathBatchSnapshot.For",
                },
                SemanticsSource = "JC…清单 §二 J05",
                ApplicableSelector = "死亡／离场等已发生事件的资格快照（控制者、子类别、关键词）",
                Responsibility = "事件发生瞬间的资格事实，跨迁区复位仍有效",
                LegacyBoundary =
                {
                    "不改 DiedAnyCharacter 的自身排除默认（R03）",
                    "不因此忽略对象此刻的区域／身份合法性",
                    "已不在墓地的对象不因保存死亡资格被强拉回",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-DEATH-FACT", "SCN-JC124-DEATH-RETURN", "SCN-WM005-DUEL-SHOWN-AND-BOARD-SEPARATE",
                    "SCN-JC124-SEPARATE-DEATH-VERSIONS", "SCN-JZ064-CURRENT-SPIRIT-ENTER",
                    "SCN-JZ064-MOZU-FLICKER-REFRESH",
                    // 【SYS-01 补项·2026-11-24】角色死亡批次与监听资格（同批同时死亡按同一离场前状态收集）
                    "SCN-SYS01B-JZ034-SAME-BATCH", "SCN-SYS01B-DEATH-COUNT-MAPPING",
                    "SCN-SYS01B-JC031-ALLY-ONLY", "SCN-SYS01B-JC045-DEPARTED-PRIEST",
                    "SCN-SYS01B-REVIVED-NO-EVENT", "SCN-SYS01B-DEATH-PREVENTED",
                    "SCN-SYS01B-INDEPENDENT-BATCHES", "SCN-SYS01B-TWO-CONTROLLERS",
                    "SCN-WM035-DEATH-LISTENER-CONTROLLER",
                    // 【2026-11-25】边界从"死亡批次"提升到"一笔原子操作"：连续消灭／多重牺牲代价
                    // （不开死亡批次）里，监听者先死也要收齐，且同一个排序窗
                    "SCN-SYS01C-ATOMIC-DEATH-GROUP", "SCN-SYS01C-DEATH-TARGET-AT-COMMIT",
                    // 【B1-2·2026-11-25】死亡缺口节点的卡级真实场景（补齐 7 节点里的 5 张，JC119 按用户口径跳过）
                    "SCN-SYS01B-JZ059-DEATH-TRAUMA", "SCN-SYS01B-JZ061-DEATH-SEARCH",
                    "SCN-SYS01B-TK009-DEATH-TIME-MARKER", "SCN-SYS01B-JZ030-DEATH-PREDICT-MARKERS",
                    // 【B1-3·2026-11-25】执行侧入口矩阵：用真实卡／真实战斗分配驱动四条生产通道，
                    // 证明「同一笔原子操作＝一组死亡」不只覆盖管理器直调，也覆盖费用与间接助手入口
                    "SCN-EFFECT-FACTS-JZ064-TRIGGER-CONTROLLER", "SCN-EFFECT-FACTS-JZ034-RESUME",
                    "SCN-EFFECT-FACTS-XQ050-PAID-COST", "SCN-EFFECT-FACTS-JC031-TWO-DEATHS",
                    "SCN-SYS01C-ENTRY-COMBAT-DAMAGE", "SCN-SYS01C-ENTRY-SACRIFICE-MANY",
                    "SCN-SYS01C-ENTRY-LOWEST-COST-DESTROY", "SCN-SYS01C-ENTRY-SACRIFICE-RETURN",
                    "SCN-JZ038-DEATH-BATCH-PROVIDER", "SCN-BQ-RECYCLE-LATENT-ACCEPT",
                    "SCN-BQ-RECYCLE-LATENT-DECLINE", "SCN-CQ038-REAL-HOST-LATENT" },
                // 【S10.3】死亡事实的其它回归面（死亡分支／死亡封印／死亡转移）
                // 【SYS-01 补项】再加入"同批死亡"的三条真实回归面：同时伤害判定、死亡分支、触发合批
                RelatedSuiteFilters = { "Death", "LCCardBatchB4Tests", "SimultaneousDamage", "TriggerSystemBatch", "Jz034SacrificeThenDestroyTests" },
                Consumers =
                {
                    new(ContractStage.Selection, "TriggerRegistry", false, "收集阶段读实时实例（J05 断点在结算期重读）"),
                    new(ContractStage.Selection, "ZoneManager.ResolveFaceDownFlip", true,
                        "按翻背前的宿主关系收集离场，再消灭旧附属，同批派发潜伏、离场和附属死亡触发"),
                    new(ContractStage.Selection, "CardManager.BeginDeathBatch", true,
                        "SYS-01 补项：最外层开批抓「离场前全场事实」（区域/地区/控制者/横置/暗藏）"),
                    new(ContractStage.Selection, "EffectEngine.ExtraDeathTriggerCount", true,
                        "同一死亡操作的额外触发提供资格按首笔死亡之前冻结，受益角色仍按本笔死亡事实判定"),
                    new(ContractStage.Selection, "CardManager.BeginDeathListenerScope", true,
                        "2026-11-25：一个原子操作＝一组死亡。最外层原子段打开作用域，"
                        + "本组**第一次死亡之前**惰性抓快照（不开死亡批次的连续消灭／多重牺牲也覆盖）"),
                    new(ContractStage.Selection, "CardManager.EndDeathListenerScope", true,
                        "2026-11-25：原子锁真正归零（`TurnManager.UnlockAtomic`）时丢弃快照，避免跨操作残留"),
                    new(ContractStage.Selection, "TriggerRegistry.HandleEvent", false,
                        "SYS-01 补项：同批死亡事件对**非事件主体**优先用批次事实判生效区/横置/暗藏/控制者"
                        + "（已离场的监听者保有本批原本有效的资格，收集结果与冲刷顺序无关）"),
                    new(ContractStage.Selection, "DeathBatchSnapshot.For", true,
                        "SYS-01 补项：离场前事实快照的唯一读取口（区域/地区/控制者/横置/暗藏），"
                        + "由 `CardManager.BeginDeathBatch` 在最外层开批时抓取"),
                    new(ContractStage.Selection, "CardManager.FlushDeathBatch", true,
                        "SYS-01 补项：批末复核死亡是否成立（批内被救回）并逐条广播；离场时机不变，故牺牲后读墓地的原语不受影响"),
                    new(ContractStage.Resolution, "TurnManager.ResolveTriggerTargetCard", true, "显式声明时传递事件卡作为作用对象"),
                    new(ContractStage.Resolution, "CardManager.ResolveDeath", true, "死亡广播前抓标志快照，版本仅写回本次事件的记录"),
                    new(ContractStage.Resolution, "EffectEngine.ExecuteVerb", true,
                        "JZ030 从该条死亡事件的 Counters 取得预测 X，并将合法的 0 保留为不检视"),
                    new(ContractStage.Resolution, "PredictionRule.Resolve", true,
                        "按锁定座位执行预测，预测 0 在取牌前结束"),
                    new(ContractStage.Activation, "CardManager.ResolveSacrificeCost", true,
                        "把实际支付的死亡事实交还发动路径，由堆叠条目保留该次 UID、类别与地区"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveTokenPlacementArea", true,
                        "JZ076 从该条发动的支付快照选取地区，按原发动座位检查结算时的标志"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveSeal", true,
                        "牌库顶封印按该条效果控制者取牌，在预测续算后重读库顶并复检显式宿主版本"),
                    new(ContractStage.Resolution, "StackEntry.ContextCardVersionId", true, "死亡触发读取自身事件完成时的版本"),
                    new(ContractStage.Resolution, "EffectValueResolver.Evaluate", true,
                        "引用已付代价的印刷费用时读取支付快照，保留普通动作的动态取值"),
                    new(ContractStage.Selection, "TriggerRegistry.MatchesEventCardGate", true,
                        "进场旁观触发读取当前有效关键词；死亡触发的敌我门禁读取离场前的监听者操控者"),
                    new(ContractStage.Selection, "EffectData.ObserveCrossAreaMove", false,
                        "自身与旁观进场能力均可声明消费跨地区移动事实"),
                    new(ContractStage.Selection, "TriggerEmitPoints.OnMove", false,
                        "事件发点记录移动前区域和新旧地区，供旁观进场区分跨区移动与普通进场"),
                    new(ContractStage.Selection, "TriggerContext.IsFirstSecretDuelWinThisTurn", false,
                        "记录胜者本回合首次获胜的事实，按声明在触发收集时消费"),
                    new(ContractStage.Selection, "EffectCondition.PredicateAtTriggerOnly", false,
                        "声明只在触发收集时评估谓词，结算沿用触发时确定的分支"),
                    new(ContractStage.Resolution, "ZoneManager.MoveToArea", false,
                        "上游区位变更出口，向移动事件提供变更前区域和实际落点"),
                    new(ContractStage.Selection, "TriggerEmitPoints.OnSealed", false,
                        "随封印事件传递迁区前的区域和灵体状态，供声明该资格的能力消费"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveEffectCore(Condition)", true, "S06：DiedAllyCharacter／DiedAllySpiritCharacter 改读死亡事实（ControllerAtDeathOrNow／HadActiveKeywordAtDeath）"),
                    new(ContractStage.Resolution, "CardInstance.SnapshotKeywordFactsAtDeath", true, "S06：ResolveDeath 广播前抓『当前有效关键词』事实（压制∪运行期∪印刷）"),
                    new(ContractStage.Resolution, "CardInstance.ControllerAtDeathOrNow", true, "S06：死前控制者（MoveToGraveyard 写入 LastControllerBeforeDeath）"),
                    new(ContractStage.Resolution, "EffectEngine.DiedVampireCharacter", true, "已用死亡瞬间子类别快照，可作正确样板"),
                    // 【B1-3·2026-11-25】执行侧"多死亡生产入口"的费用与间接助手通道。
                    // 它们都**不开死亡批次**（要求逐张依次离场），监听资格只由
                    // `CardManager.BeginDeathListenerScope`（原子段开时）保证 —— 谁持有原子段、谁负责收集与开窗。
                    new(ContractStage.Resolution, "EffectEngine.PaySacrificeManyCost", true,
                        "B1-3：多重牺牲代价逐张 `ResolveDeath(Sacrifice)`（牺牲＝死亡，时序不变）；"
                        + "原子段由 `TurnManager.ActivateAbilityWithChoicesAsync` 持有（入堆叠之前支付），"
                        + "监听资格靠操作级作用域，解锁后只开一个排序窗。代表卡 CQ027"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveSacrificeAndReturnGroup", true,
                        "B1-3：JZ035「先完成整批牺牲，再逐个回场」——整批死亡与回场不得交错；"
                        + "死亡事实逐张记录、回场按死亡时的版本复检。代表卡 JZ035"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveRandomLowestCost", true,
                        "B1-3：随机最低费用消灭（间接助手出口，另一条与 `DestroyLowestCostCharacterAsync` 并列）；"
                        + "消灭走 `DestroyInstance` ⇒ 同样落在当前原子操作与本组死亡事实内"),
                    new(ContractStage.Resolution, "TurnManager.PlayCard（SacrificeMany 额外费用）", true,
                        "B1-3：打出／现身的「牺牲 N 个」额外费用在付费之后逐张 `ResolveDeath(Sacrifice)`；"
                        + "原子段由 `PlayCard`／`RevealCovert` 自身持有，费用失败时不牺牲（先付费后牺牲的顺序不变）"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = EventSealedHost,
                SharedEntrySymbols =
                {
                    "EffectEngine.ResolveHostSubjectChecked",
                    "TriggerRegistry.SealedHostKind",
                },
                SemanticsSource = "JC…清单 §二 J06；C10（宿主类别已修）",
                ApplicableSelector = "『该角色』由封印关系确定的事件（OnSealed 触发与其后续动作）",
                Responsibility = "『该角色』绑定事件宿主 UID／版本，缺宿主即失败",
                LegacyBoundary =
                {
                    "不重定义 TriggerBySelf",
                    "不为宿主目标额外套屏障等目标限制",
                    "宿主缺失时不回落来源卡",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-SEALED-HOST-LEFT" },
                RelatedSuiteFilters = { "SealedHost" },
                Consumers =
                {
                    new(ContractStage.Selection, "TriggerRegistry.SealedHostKind", true, "类别门禁已接入（C10）"),
                    new(ContractStage.Selection, "TriggerRegistry(SealedHostRef 统一盖章)", true, "S06：OnSealed 播出时锁 UID＋版本，收集汇合点统一盖上（十几处 Add 不漏）"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveHostSubjectChecked", true, "S06：动作期按事实锁复核；失配即 NotPerformed，不回落来源/不重选新宿主"),
                    new(ContractStage.Resolution, "EffectEngine.SuppressPrintedTextAndIconsForTurn", true, "WM069：事件宿主经版本复核后进入限时文本空白及图标失去层"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = SettlementLifecycle,
                SharedEntrySymbols =
                {
                    "SettlementSession.Resume",
                    "EffectEngine.HasPendingSettlement",
                    "AreaManager.TryDeferResolveAreaWonForOrdering",
                },
                SemanticsSource = "XQ…清单 §二 Q04；JC…清单 §三 V02",
                ApplicableSelector = "任何会挂起等待回包的效果链（数值／指示物／检索／检视／分支询问）",
                Responsibility = "等待、续算、完成／终止、清理与锁归属",
                LegacyBoundary =
                {
                    "不新增原子期响应窗口",
                    "不取消已有选择",
                    "不保留两套互不知道的收尾所有者",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-PENDING-ZONE", "SCN-CONTRACT-PENDING-STACK-UI",
                    "SCN-CONTRACT-PENDING-CONTINUOUS-WINDOWS",
                    "SCN-CONTRACT-AREA-WIN-ORDER-RESUME-AFTER-SETTLED",
                    // 【SYS-01·2026-11-24】原子分段嵌套（内层释放不开窗/最外层整批派发）与"真实完成才清理区位与展示"
                    "SCN-SYS01-ATOMIC-NESTED-RELEASE", "SCN-SYS01-SETTLEMENT-NO-EARLY-CLEANUP",
                    "SCN-PLAY-GATE-ATOMIC-AUTHORITY", "SCN-WM086-ASSET-COST-BEFORE-TAP",
                    // 【JZ-F01·2026-11-24】真实卡验证：同一次原子操作里的两条合格触发（付费／效果两条现身路径）
                    // 必须合成**一个**排序窗、顺序可换、`OrderContextId` 同一；【JZ-F02】付费现身按最终落点判迟缓
                    "SCN-JZ-F01-PAID-REVEAL-ONE-ORDER-BATCH", "SCN-JZ-F01-EFFECT-REVEAL-ONE-ORDER-BATCH",
                    "SCN-JZ-F02-PAID-REVEAL-FINAL-AREA-SLOW",
                    // 【JZ-F09·2026-11-24】能力发动在目标／代价窗取消 ⇒ 释放**本次**持锁且不付代价、不入栈；
                    // 【JZ-F10】「先公开展示、再移动」用结算会话分段，展示未回执期间牌仍在手牌
                    "SCN-JZ021-CANCEL-RELEASES-LOCK", "SCN-JZ067-REVEAL-BEFORE-TOP",
                    "SCN-JZ028-SEARCH-PUBLIC-DISPLAY-BEFORE-LANDING", "SCN-JZ046-INSPECT-SEAT-AND-SETTLEMENT",
                    "SCN-JZ014-HAND-DISPLAY-AND-SEAT", "SCN-JZ014-PUBLIC-HAND-DISPLAY-UI",
                    "SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL", "SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL-UI",
                    "SCN-JZ073-PAID-REVEAL-ZERO-DEFENSE",
                    // 【SYS-01D·2026-11-25】领袖／道途／独有不「不开锁」：同步段内取原子分段
                    // → 单一有效请求串行收敛 → 回包复检 → 牺牲 → 状态提交 → finally 成对释放并整批派发
                    "SCN-SYS01D-LEADER-HOLD-UNTIL-COMMIT", "SCN-SYS01D-PATH-CHOOSE-THEN-ORDER",
                    "SCN-SYS01D-UNIQUE-CONTROL-CONFLICT", "SCN-SYS01D-LEADER-UNIQUE-SERIAL",
                    "SCN-SYS01D-ABORT-ONLY-CURRENT",
                    // 【B1-4·2026-11-25】原子锁与合批复核：两条既有真实用例此前只在各自套件里跑，
                    // 没有进本契约 ⇒ 门禁跑不到、不能算该能力的证据。
                    //  · JZ064＋JZ065 同场：第三张灵体封印触发的**两个**能力必须合成同一个排序窗；
                    //  · XQ044：检索窗挂起期间事务卡仍在堆叠、未落地（B4-1「展示期间仍在原区」的前置）
                    "SCN-JZ064-JZ065-ONE-WINDOW", "SCN-XQ044-1-PENDING-STILL-ON-STACK",
                    // 【B2-1·2026-11-26】SYS-02 现身与进入地区：进场／现身触发在**真实入口**
                    // （`MoveToArea`／`MoveToAttachedZone`／`RevealCovert`）下必须真的被收集并结算——
                    // 此前 CQ 这批卡只有「结构锁 + 直接 ResolveEffect」的用例，收集不到也全绿。
                    "SCN-CQ002-ENTER-REAL-SEARCH", "SCN-CQ009-UNCOVER-REAL-DUEL",
                    "SCN-CQ011-ENTER-REAL-TOKEN", "SCN-CQ016-ENTER-REAL-LOCK",
                    "SCN-CQ019-ENTER-REAL-CHARGE", "SCN-CQ019-ENTER-REAL-CHARGE-NEG",
                    "SCN-CQ025-ENTER-REAL-DUEL", "SCN-CQ032-ENTER-REAL-DUEL",
                    "SCN-CQ034-UNCOVER-REAL-DUEL", "SCN-CQ037-ENTER-REAL-DUEL",
                    // 【B2-1·2026-11-26·JZ 批】同一条判据，各自的真实入口不同：
                    // 检索／选目标／选玩家／预测／结附进场／强制群体伤害／现身牺牲。
                    "SCN-JZ002-ENTER-REAL-SEARCH", "SCN-JZ024-UNCOVER-REAL-SACRIFICE",
                    "SCN-JZ024-UNCOVER-REAL-SACRIFICE-NEG", "SCN-JZ025-ENTER-REAL-SEAL",
                    "SCN-JZ033-ENTER-REAL-DAMAGE", "SCN-JZ041-ENTER-REAL-PREDICT",
                    "SCN-JZ043-ENTER-REAL-BRANCH", "SCN-JZ049-ENTER-REAL-MILL",
                    "SCN-JZ053-ENTER-REAL-RECUR", "SCN-JZ062-ENTER-REAL-SEARCH",
                    "SCN-JZ069-ENTER-REAL-CURB",
                    // 【B2-1·2026-11-26·XG 批】现身分档袭击／旁观进场（本批修 `TargetIsEventCard` 缺口）／
                    // 卡面词条「时间标志1」／结附秘社后对抗。
                    "SCN-XG011-UNCOVER-REAL-STRIKE", "SCN-XG013-ENTER-REAL-TIME-MARKER",
                    "SCN-XG013-ENTER-REAL-TIME-MARKER-NEG", "SCN-XG016-ENTER-REAL-TIME-MARKER",
                    "SCN-XG048-ENTER-REAL-DUEL",
                    // 【B2-2·2026-11-26·非手牌打出】来源区（墓地／封印区）真实走 `PlayCard`：
                    // 许可前提、额外费用（弃红／牺牲X）、落点必须由玩家声明、拒绝时无副作用。
                    "SCN-CQ014-GRAVE-REAL-PLAY", "SCN-CQ014-GRAVE-NO-PREREQ",
                    "SCN-JZ052-GRAVE-REAL-PLAY", "SCN-JZ063-SEALED-REAL-PLAY",
                    "SCN-JZ036-ATTACH-HOST-AREA", "SCN-JZ036-COUNCIL-HOST-FAIL-CLOSED",
                    // 【B3-1·2026-11-26·身份锁】来源版本在结算前变化即整条跳过：
                    // 机动（JZ047 雷鸟／ZHWM048 背面）、宿主闪烁收藏（JZ007）、死亡封印（JZ066）、快速转变（WM048）。
                    "SCN-JZ047-MANEUVER-REAL-MOVE", "SCN-ZHWM048-MANEUVER-REAL-MOVE",
                    "SCN-JZ007-HOST-FLICKER-COLLECT", "SCN-JZ007-VERSION-LOCK",
                    "SCN-JZ066-DEATH-SEAL", "SCN-JZ066-VERSION-LOCK",
                    "SCN-WM048-QUICK-TRANSFORM-REAL",
                    "SCN-XG005-RESET-STEP-ASSETS-BEFORE-TAX",
                    "SCN-XG002-COPY-IS-EFFECT-AFTER-ORIGINAL-TERMINATED" },
                RelatedSuiteFilters = { "Pending", "LcFeedbackUi", "CardMoveAnimTests",
                    // 【SYS-01D】规则性牺牲的原子段与收敛顺序
                    "RuleSacrificeLock", "P4Leader", "P3PathUniqueness", "P5VictoryAndUnique", "PlayGateDiagnostics" },
                Consumers =
                {
                    new(ContractStage.Resolution, "EffectEngine.TryResetCardAsync", true,
                        "步骤与效果共用重置前支付门禁，等待时保留步骤、横置状态与原子锁"),
                    new(ContractStage.Resolution, "TurnManager.QueueSpellEffectCopyAsync", true,
                        "使用打出时快照，完成适用的目标选择后才推入独立效果条目，原卡离栈不影响该条目"),
                    new(ContractStage.Resolution, "EffectEngine.HasPendingSettlement", true, "FIX06 起作为『链未结束』判据"),
                    new(ContractStage.Activation, "TurnManager.CheckPlayCardGate", true, "普通打出须在权威侧过原子锁门禁；已授权的免费快速打出保留内部入口"),
                    new(ContractStage.Activation, "TurnManager.CheckAssetPlayPreparation", true, "资产打出准备共用来源、忠诚、目标及可报价费用校验，校验通过才横置"),
                    new(ContractStage.Resolution, "TurnManager.FlushPendingSorceryCleanup", true, "FIX06 起只清理一次，尊重效果已指定去向"),
                    new(ContractStage.Resolution, "TurnManager.OnEngineChainSettled", true, "**挂起-续算**路径的唯一收尾入口"),
                    new(ContractStage.Resolution, "TurnManager.RevealCovert", true,
                        "进堆叠记录地区附属现身类型，结算在实际落点恢复地区结附"),
                    new(ContractStage.Selection, "CardUI.OnGuiInput", true, "读取共享现身来源资格，双击提交现身请求"),
                    new(ContractStage.Selection, "ArenaOl.RegisterOnlineCardUI", true, "所有联机卡 UI 幂等订阅付费现身信号"),
                    new(ContractStage.Resolution, "TurnManager.BeginAtomicSection", true,
                        "SYS-01：原子操作的**嵌套计数**所有者；出牌／现身／能力发动／群体选目标／对抗共用，"
                        + "内层释放（`EndAtomicSection`/`ExitAtomicWhenIdle`）不得解锁"),
                    new(ContractStage.Resolution, "TurnManager.ReleaseAtomicAndFlushTriggers", true,
                        "SYS-01：每个原子段的**唯一收尾点**——最外层归零才解锁并把握锁期间收集的触发整批派出（不分多次）"),
                    new(ContractStage.Resolution, "EffectEngine.FinishAskBranchAsync", true, "分支回包后由当前结算会话完成清理，忽略已被替换的请求"),
                    new(ContractStage.Resolution, "StackManager.ToSnapshot", true, "整链挂起期间保留正在结算的同一条目"),
                    new(ContractStage.Resolution, "ArenaOl.TickSnapshotAndChoices", true,
                        "按答复席应用权威快照，相关表现完成后才呈现选择窗口"),
                    new(ContractStage.Resolution, "StackEntryUI.UpdateProjectedEntry", false,
                        "连续窗口共享同一已显示堆叠控件，更新投影供后续目标箭头与悬浮读取"),
                    new(ContractStage.Resolution, "ArenaOl.RetireStackEntry", true, "权威快照移除条目后才播放退场动画"),
                    new(ContractStage.Resolution, "ArenaOl.PlayPublicMoves", true, "消费已提交快照中的公开迁区并按顺序播放"),
                    new(ContractStage.Resolution, "ArenaOl.PlayCovertShuffle", false,
                        "消费快照的洗混分组事件，聚拢和散开同组匿名卡背"),
                    new(ContractStage.Resolution, "CardFlyLayer.Adopt", false, "通用控件只推进位置和落点回调，通过 ArenaOl 消费快照"),
                    // 【转变·2026-11-27】快照门禁本身也是一个"消费者"：它决定这份快照要不要重建卡片层、
                    // 要不要抓动画起点。漏认一个视觉字段（转变 `IsTransformed` 就这么漏了）⇒ `animate=false`
                    // ⇒ 起点表都不建 ⇒ 该类动画整体消失，且没有任何日志可查。
                    // 因为它纯判定、不执行动作，`blocking=false`。
                    new(ContractStage.Resolution, "CardVisualChange.HasChange", false,
                        "客户端快照门禁：『卡还在原区但看起来变了』⇒ 是否抓动画起点（位移/翻面/横置/转变）"),
                    // 【JZ072/073·2026-11-27】身份标（附属／封印）是**快照落地后的表现**，读的是实例的区域身份
                    // 与朝向：翻面（背面朝上）必须不打标，正面回来再打上。它纯展示、不执行动作 ⇒ `blocking=false`。
                    new(ContractStage.Resolution, "CardRoleMarker.ApplyFor", false,
                        "客户端卡面身份标：按区域身份+朝向决定是否显示「附属/封印」（翻面后必须清除）"),
                    new(ContractStage.Resolution, "TurnManager.ResolveStackTop（同步收尾末尾）", true, "S07：**纯同步**结算（无挂起/无延后工作）也标会话完成——此前只挂挂起路径，会话永远停在 Active"),
                    new(ContractStage.Resolution, "SettlementSession（Contracts/SettlementSession.cs）", true, "S07：状态（Active/AwaitingInput/Completed/Aborted）、会话号、挂起请求号、收尾幂等的**唯一**所有者；不驱动结算，只提供判据"),
                    new(ContractStage.Resolution, "EffectEngine.AbortSettlement", true, "S07：换局终止会话并丢弃 `_deferredSorcery`／检视批次／挂起链（原先会活过换局）"),
                    new(ContractStage.Resolution, "EffectEngine.TryBeginSettlementTail", true, "S07：同一结算世代只放行一次收尾；会话 Aborted 时不执行"),
                    new(ContractStage.Resolution, "TurnManager.ActivateAbilityWithChoicesAsync（取消清理）", true,
                        "JZ-F09：目标窗／代价窗取消或回包为空时走与成功流程共用的 `finally` 出口释放**本次**持锁；"
                        + "外层原子段仍在 ⇒ 不开响应窗、不派发触发；不横置、不牺牲、不入栈、不放标志"),
                    new(ContractStage.Resolution, "EffectEngine.ResolveRevealThenPutOnTopAsync", true,
                        "JZ-F10：公开展示（`InspectCards` 强制回执）与移动分两段——展示期牌仍在手牌、堆叠仍结算中；"
                        + "回执到达后才置顶并接续后续动作；重复／过期回包不再移动"),
                    new(ContractStage.Resolution, "EffectEngine.SearchViaGatewayForAsync", true,
                        "声明公开展示先于迁区时，等待双方确认，复检选中牌身份后再提交迁区"),
                    new(ContractStage.Resolution, "EffectEngine.ConfirmPublicCardDisplayAsync", true,
                        "牌库检索与手牌置入共用公开投影、双方确认及原区身份复检"),
                    new(ContractStage.Resolution, "EffectEngine.FlushInspectBatchMidChain", true,
                        "使用发动席位的私密检视先于从属动作，复检被锁定的目标"),
                    // 【SYS-01D·2026-11-25】领袖／道途／独有规则性牺牲的原子段所有者与收敛循环。
                    // 旧实现只把"请求＋等待"包进 `HoldDecisionAsync`，牺牲落地瞬间不持锁，
                    // `LeaderRule` 还用 `BeginTriggerBatch` 冒充规则层持锁（只延迟排序）。现在统一到调度器。
                    new(ContractStage.Resolution, "RuleSacrificeScheduler.Request", true,
                        "SYS-01D：三条规则的**唯一**入口。在**同步段内、任何 await 之前**取原子分段，"
                        + "同一控制者同类请求只留一条（`Newest` 取最新诱发者），保证一次只开放一个有效请求"),
                    new(ContractStage.Resolution, "RuleSacrificeScheduler.RunAsync", true,
                        "SYS-01D：单一收敛循环（领袖 → 道途 → 独有），每轮按新场况重算候选；"
                        + "`finally` 先 `NotifyResolutionSettled` 再 `ReleaseAtomicAndFlushTriggers`，外层仍在执行时继续持有；"
                        + "跨局（epoch 变化）只丢弃不落地"),
                    new(ContractStage.Resolution, "RuleSacrificeScheduler.Sacrifice", true,
                        "SYS-01D：规则性牺牲的**唯一**死亡入口（独有走 `ResolveRuleSacrifice`，其余走 `ResolveDeath(Sacrifice)`），"
                        + "以「是否真的离开场上」判进展，未离开即登记 `_blocked` 并留原因退出"),
                    new(ContractStage.Resolution, "ZoneManager.MoveToAttachedZone", true,
                        "SYS-01D：结附落点整段包进 `BeginTriggerBatch`，顺序改为 `FireMoved → EnterTrigger → RegisterPersistent → OnMove → OnAttachmentLanded`；"
                        + "原先是 `FireMoved` 早于 `EnterTrigger`，规则检查跑在附属进场触发收集之前"),
                    new(ContractStage.Resolution, "ZoneManager.OnAttachmentLanded", true,
                        "SYS-01D：附属区落点完成后的规则检查点（与角色侧 `OnCardEnteredArea` 同款时机）；"
                        + "`IsAttachmentLanding` 让 `OnPostMove` 让位，避免同一落点问两次"),
                    new(ContractStage.Resolution, "LeaderRule.EnforceUntilOne", false,
                        "SYS-01D：只做登记（日志＋`RuleSacrificeScheduler.Request`）；"
                        + "不再自己起异步链、不再用 `BeginTriggerBatch` 充当规则层持锁"),
                    new(ContractStage.Resolution, "PathRule.RuleDeclaredOnField", true,
                        "SYS-01D：调度器每轮重算「是否有道途声明」的公开判据，避免把规则检查固化成一次性闸门"),
                    new(ContractStage.Resolution, "UniqueRule.IdentitiesOnField", true,
                        "SYS-01D：调度器每轮重算场上独有身份集合；重入防御从 `UniqueRule._inEnforce` 迁到调度器 `_running`"),
                    new(ContractStage.Resolution, "GameInitializer（夺控领袖重查）", true,
                        "SYS-01D：`OnPostMove` 给纯夺控（`detailId == \"夺控\"` 且卡仍在原槽）补 `LeaderRule.EnforceOnEntry`；"
                        + "移动换边（同一次移动已由角色进场查过）不重复问"),
                    new(ContractStage.Resolution, "TurnManager.Reset（规则牺牲调度器换局推进）", true,
                        "SYS-01D：换局推进 `_epoch` 并清空在飞请求，迟到回包不落地到新局"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = ChoiceProtocol,
                SharedEntrySymbols =
                {
                    "ChoiceSeatRules.RoleOf",
                    "EffectEngine.AskCounterChoiceViaGatewayAsync",
                    "EffectEngine.MoveToChosenAdjacentAreaAsync",
                    "EffectEngine.PushActivationToStack",
                },
                SemanticsSource = "制作指南/卡文落地十问.md §九；ChoiceSpecAuditTests 现有口径",
                ApplicableSelector = "任何需要玩家选择的窗口（Kind／阶段／座位／取消／headless 兜底）",
                Responsibility = "向谁问、问什么、怎么取消、无 UI 时如何确定性兜底",
                LegacyBoundary =
                {
                    "不把所有可选支付改为通用 Pay 弹窗",
                    "不改变决策窗推给谁的既有裁定（ChoiceSeatRules.RoleOf）",
                },
                RequiredScenarioIds = { "SCN-CONTRACT-CHOICE-SEAT",
                    // 【JZ-F09／F10·2026-11-24】取消必须回到"可继续操作"（本次持锁归还、无侧效）；
                    // 公开展示窗是强制回执（不给取消口），展示与移动分属两个阶段
                    "SCN-JZ021-CANCEL-RELEASES-LOCK", "SCN-JZ067-REVEAL-BEFORE-TOP",
                    "SCN-WM062-BOUNDARY-791FEB57AA", "SCN-WM093-BOUNDARY-405B71B7B6",
                    "SCN-SECRET-DUEL-REWARD-CANCELLATION-DISPLAY" },
                RelatedSuiteFilters = { "ChoiceSpec", "ChoiceSeat", "RuleManagementSettlement", "ActivationRequesterChain",
                    "LcFeedback", "Trauma", "Guard" },
                Consumers =
                {
                    new(ContractStage.Activation, "PlayerActionService.ResolveActivationActivator", false,
                        "上游依赖登记：窗口前的请求者／优先权门禁。并非 ChoiceSeatRules 的直调消费者，保持 Wired=false；改动须跑 ActivationRequesterChainTests"),
                    new(ContractStage.Selection, "ChoiceSeatRules.RoleOf", true, "决策窗归属唯一源"),
                    new(ContractStage.Selection, "IInputGateway.RequestChoice", true, "将权威请求交给指定座位"),
                    // 【2026-12-05】改为未接线：这个窗口只负责"确认本次资产手势（打出/横置/取消）"，
                    // 确认后把控制权交回出牌流程，本身**不**调契约的任何公共入口（座位归属、取目标、
                    // 入堆栈都在上游/下游）。标 Wired=true 会让架构门禁去找入口而找不到——
                    // 那是"宣称已迁移"的假账，按 `PlayerActionService.ResolveActivationActivator`、
                    // `OnlineStrengthWindow.TryAllocate` 的既有纪律登记为上游依赖。
                    new(ContractStage.Selection, "AssetGestureChoiceWindow.Complete", false,
                        "上游依赖登记：确认资产手势后解除输入占用并交回出牌流程，不直调契约入口；改动须跑 AssetGesture/ChoiceWindow 相关套件"),
                    new(ContractStage.Selection, "SecretDuelRule.OptionLabels", true,
                        "胜者选择奖励前按同一秘社落点标明放置或抵消"),
                    new(ContractStage.Selection, "TurnManager.TryReplaceDrawWithSealedCardAsync", true,
                        "由抓牌者本人选择封印牌，遵守该座位的可见性，并在回包后复检宿主、封印牌及会话代次。"),
                    new(ContractStage.Resolution, "EffectEngine.MoveToChosenAdjacentAreaAsync", true,
                        "潜伏完成后按角色当前地区列相邻候选，等待回包并复检身份与地区；取消只跳过移动"),
                    new(ContractStage.Selection, "CombatManager.AskToUseStrengthIconsAsync", true,
                        "算分前按行动顺位串行询问，回包后复核已选实例和资格"),
                    new(ContractStage.Resolution, "EffectEngine.ResolvePayOrTerminateCausePlay", true,
                        "由触发事件绑定的原卡牌条目确定费用席位，拒付时只移除该条目"),
                    new(ContractStage.Selection, "ClientMatchView.HandleMessage", false, "传输层在战场页尚未挂载时保留起手前的决定请求"),
                    new(ContractStage.Selection, "MatchHost.StartMulligan", true, "等双方起手前决定及发牌完成后进入调度"),
                    new(ContractStage.Activation, "ServerMatchFactory.Create", false, "装配层检测起手前的决定窗口，将发牌交给网关就绪后的开局流程"),
                    new(ContractStage.Selection, "CardPickWindow.Init", false,
                        "呈现权威选择请求中的候选，包括只能呈现卡背的对象"),
                    new(ContractStage.Selection, "OnlineStrengthWindow.TryAllocate", false,
                        "分配交互上游依赖：按权威UID识别投影重绑对象；沿用分池与确认协议，不是ChoiceSeatRules的直调迁移"),
                    new(ContractStage.Selection, "CardUI.SetAllocationDisplay", false,
                        "分配结果显示依赖：完整显示伤害/创伤/护卫，统一层级且不截获鼠标；不宣称已迁移决策座位规则"),
                    new(ContractStage.Resolution, "EffectEngine.AskCounterChoiceViaGatewayAsync", true, "指示物选择链（XQ021）：S07 实测 `Kind=SelectCounter` 真挂起、取消即不发动；经 `AskAsync` 统一记账"),
                    new(ContractStage.Selection, "EffectEngine.ShowRevealedHandCardOnlineAsync", true,
                        "JZ-F10：公开展示走 `Kind.InspectCards`＋`ForceChoice`（无取消口），回执后才允许移动该牌"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = VisibilityAuthorization,
                SharedEntrySymbols =
                {
                    "CovertInspectRule.CanViewerSeeCardFace",
                    "DeckTopInspectRule.CanInspectOwnDeckTop",
                    "GameInitializer.FillDeckTopPeekPlayers",
                    // 牌顶授权的**传输通道**：`SnapshotFilter` 只消费这份名单（不重判规则），
                    // 所以名单字段本身就是本契约的公共入口之一；否则"按名单过滤"会被误判成绕过。
                    "GameSnapshot.DeckTopPeekPlayers",
                },
                SemanticsSource = "JC…清单 §二 J08；LC001 牌顶查看（已修）",
                ApplicableSelector = "任何『你可以查看／检视』类授权及其快照与客户端投影",
                Responsibility = "授权→定点快照→客户端可见／撤权",
                LegacyBoundary =
                {
                    "不为显示方便泄漏牌库全序或对手隐藏信息",
                    "客户端不独立从旧模板猜授权",
                    "禁止默认越权（旧快照缺字段须按不可见处理）",
                },
                RequiredScenarioIds =
                {
                    "SCN-CONTRACT-VISIBILITY-REVOKE",
                    "SCN-CONTRACT-VISIBILITY-ONLY-OWNER",
                    "SCN-CONTRACT-VISIBILITY-DECK-TOP",
                    // 【SYS-03a】非手牌来源（墓地）的权威资格与撤权；【SYS-06】检索只展示已提交的选中牌
                    "SCN-SYS03A-GRAVE-PLAY-PERMISSION", "SCN-SYS06-SEARCH-SHUFFLE-REVEAL-TOP",
                    // 【JZ-F03·2026-11-24】印刷 ∪ 效果授予的来源资格逐座位投影；真实手势（墓地面板双击）→ 选择窗；
                    // 【JZ-F04】检索只公开**实际取走**的牌（含"未取走不得公开"的负例）
                    "SCN-JZ-F03-GRAVE-PLAY-PROJECTION", "SCN-JZ052-SOURCE-ZONE-GESTURE",
                    "SCN-JZ-F04-SEARCH-REVEAL-ONLY-TAKEN", "SCN-JZ-F04-JZ028-REVEAL-ONLY-PICKED",
                    "SCN-JZ028-SEARCH-PUBLIC-DISPLAY-BEFORE-LANDING", "SCN-JZ046-INSPECT-SEAT-AND-SETTLEMENT",
                    "SCN-JZ014-HAND-DISPLAY-AND-SEAT", "SCN-JZ014-PUBLIC-HAND-DISPLAY-UI",
                    "SCN-MSJZ04-OPENING-SEARCH-LIMIT", "SCN-JZ-AREA-ATTACHMENT-COVERT-MARKER",
                },
                RelatedSuiteFilters = { "Covert" },   // 【S10.3】旧表 CovertInspect／P4Covert 合并为一个过滤器
                Consumers =
                {
                    new(ContractStage.Resolution, "EffectEngine.ResolveUnionSearchAsync", true,
                        "双区检索的区域选择、私有候选和洗牌都属于原效果座位"),
                    new(ContractStage.Resolution, "EffectEngine.ConfirmPublicCardDisplayAsync", true,
                        "只公开选中的牌，双方确认时该牌仍保留在原区"),
                    new(ContractStage.Resolution, "ArenaOl.FlushRevealLog", false,
                        "首帧建立公开展示基准，实时展示可见，重新接入不回放历史"),
                    new(ContractStage.Selection, "CovertInspectRule", true, "S09：补上**文本失活**门禁（`CardInstance.TextBlanked`）——JC101 清空 JC057 文本后不再授权；未横置／本地区／控制者三条件原本已判"),
                    new(ContractStage.Selection, "DeckTopInspectRule", true, "S09：同一道文本失活门禁；区域限定（争夺区／附属区）与控制者比对原本已判"),
                    new(ContractStage.Resolution, "CardInstance.TextBlanked", true, "S09：`ApplyTextBlank` 写 true、`ReapplySuppressions` 重算写 false，与 `_textBlankedCards` 同一时刻变化；只给两个静态纯函数读，`IsTextBlank` 判定未改"),
                    new(ContractStage.Selection, "TurnManager.EnsureTargetThenPushAsync", true, "秘密计划目标按同一快照规则提供卡背占位"),
                    new(ContractStage.Selection, "CardPickChannel.Decide", false,
                        "消费权威投影提供的卡面或卡背以选择呈现控件，授权由服务端决定"),
                    new(ContractStage.Resolution, "SnapshotFilter.FilterDeckTopPeek", true, "LC001：按玩家定点过滤——只有 `DeckTopPeekPlayers` 里的座位拿到顶牌，其余恒 null"),
                    new(ContractStage.Resolution, "GameInitializer.FillDeckTopPeekPlayers", true, "LC001：授权名单每次建快照现算（不缓存），来源变暗藏／横置／离场／被清空文本即撤销"),
                    new(ContractStage.Resolution, "EffectEngine.ApplyTextBlank", true, "S10.3：写 `CardInstance.TextBlanked` 的**唯一入口**（JC101 之类）——改它即改『哪些授权仍然成立』，故 EffectEngine.cs 也属于本契约"),
                },
            });

            list.Add(new EffectContractDescriptor
            {
                ContractId = CostSharedOneshot,
                SharedEntrySymbols =
                {
                    "EffectEngine.GetCostModification",
                    "EffectEngine.ConsumeCostModification",
                    "EffectEngine.ScopeMatchesChannel",
                },
                SemanticsSource = "JC…清单 §二 C07；执行包 §11 U01",
                ApplicableSelector = "『下一张…减少 N』类一次性优惠（多适用通道）",
                Responsibility = "一笔优惠、多适用通道、共消费一次",
                LegacyBoundary =
                {
                    "不拆成两个次数",
                    "不改费用通道默认（CostScope）",
                    "不把 U01（JC055）泛化为『凡写打出即含现身』",
                },
                RequiredScenarioIds =
                {
                    "SCN-CONTRACT-COST-ONCE",
                    "SCN-CONTRACT-COST-QUERY-NO-CONSUME",
                    "SCN-CONTRACT-COST-SINGLE-CHANNEL",
                },
                RelatedSuiteFilters = { "BtCostChannel" },
                Consumers =
                {
                    new(ContractStage.Activation, "TurnManager.PlayCard（打出通道）", true, "S08：`GetCostModification(…, 缺省通道)` → 支付成功后才 `costModApplied>0 && ConsumeCostModification`；忠诚/额外费用/费用不足都在消费前 return"),
                    new(ContractStage.Activation, "TurnManager.RevealCovert（现身通道）", true, "S08：通道实参 `\"现身\"`，与打出同一配对顺序（查询→付费→按已用量消费）；U01 双通道共用一笔"),
                    new(ContractStage.Resolution, "EffectEngine.ApplyCostModification（登记）", true, "S08：一次性条目唯一登记入口；`Args[3]=\"一次性\"` ⇒ ConsumeOnce，`Args[4]` ⇒ CostScope（缺省仍为『打出』）、`Duration` 含『回合结束』才登记"),
                    new(ContractStage.Resolution, "EffectEngine.GetCostModification（查询）", true, "S08：只读，不改条目（客户端角标可反复查）；减免额＝时效条目＋动态持续声明之和"),
                    new(ContractStage.Selection, "CostModFilter.Matches", true, "筛选打出牌及对应的费用修正条目"),
                    new(ContractStage.Selection, "CostModSnap.AttachmentHostFilter", true, "客户端在实际宿主尚未选定时不显示条件折扣"),
                    new(ContractStage.Resolution, "EffectEngine.ConsumeCostModification（消费）", true, "S08：只摘 ConsumeOnce 且通道匹配的条目；可再生项只标本回合已用；跨通道不误摘"),
                    new(ContractStage.Resolution, "EffectEngine.ScopeMatchesChannel", true, "S08：通道判定唯一源——单值／逗号组合／`全部`；未登记通道不匹配即 false（U01 不许泛化的落点）"),
                    new(ContractStage.Resolution, "EffectEngine.RegisterPersistent(ContinuousCostMod)", true, "S08：持续减费按 `CostScope` 登记并幂等（JC026 打出／JC033 现身），默认值未改"),
                },
            });

            return list;
        }
    }
}
