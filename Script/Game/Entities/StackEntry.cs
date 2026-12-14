using Script.Game.Entities;
using Script.Data.Effects;
using System.Collections.Generic;

namespace Script.Game.Entities
{
    public sealed record CoreAbilityTargetDeclaration(CardInstance Core, EffectData Ability,
        IReadOnlyList<Script.Data.Effects.Contracts.LockedCardRef> Targets);

    /// <summary>
    /// 堆叠条目数据模型。卡片进堆叠与效果进堆叠统一用此结构表示。
    /// 规则：堆叠遵循 LIFO（后进先出），列表中末尾为堆叠顶。
    /// </summary>
    public class StackEntry
    {
        // Client projections usually carry no execution choices. Keep independent mutable lists
        // on first access, while preserving explicit null assignments from callers.
        private struct EntryList<T>
        {
            private List<T> _items;
            private bool _assigned;

            internal List<T> Value
            {
                get
                {
                    if (!_assigned) Value = new List<T>();
                    return _items;
                }
                set { _items = value; _assigned = true; }
            }
        }

        private EntryList<StackModePick> _modePicks;
        private EntryList<string> _targetCardUids;
        private EntryList<int> _targetVersionIds, _targetPlayerIds;
        private EntryList<StackFreePlace> _freePlaceChoices;

        internal Script.Net.PublicHistoryEvent PublicHistoryStart { get; set; }
        internal Script.Net.PublicHistoryOutcome HistoryOutcome { get; set; }
        internal int? HistoryPaidMana { get; set; }
        internal string HistoryCostText { get; set; }
        internal bool HistoryRevealedPlan { get; set; }
        internal List<string> HistoryDetails { get; set; }
        internal List<string>[] HistoryInspections { get; set; }
        internal StackEntry CausePlay { get; set; }
        internal StackEntry ChosenStackEntry { get; set; }
        internal StackEntry CapturedSpellCopy { get; set; }
        internal IReadOnlyList<EffectMode> OrderedActivationModes { get; set; }
        internal CardInstance CoreAbilitySourceAtDeclaration { get; set; }
        internal EffectData CoreAbilityAtDeclaration { get; set; }
        internal CoreAbilityTargetDeclaration CoreTargetDeclaration { get; set; }

        internal void ApplyCoreTargetDeclaration(CoreAbilityTargetDeclaration declaration)
        {
            CoreTargetDeclaration = declaration;
            if (declaration == null) return;
            foreach (var target in declaration.Targets)
                if (target?.IsLocked == true && !Targets.Exists(item => item.CardUid == target.Uid))
                    Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Card, CardUid = target.Uid });
        }
        internal bool NonResponsiveCoreEntry { get; set; }
        internal int HandSorceryStackVersion { get; set; } = -1;

        /// <summary>宣告时私下选中的手牌。仅用于权威结算，不加入公开目标投影。</summary>
        internal Script.Data.Effects.Contracts.LockedCardRef HandPlacementChoice { get; set; }

        /// <summary>操控该条目的玩家（用于响应权）</summary>
        public int OwnerId { get; set; }

        /// <summary>控制该条目的玩家（用于箭头着色 / 控制者语义）。夺控场景与 OwnerId 不同，
        /// 堆叠箭头须按控制者颜色绘制（核心需求 / D31）。未显式设置时默认等于 OwnerId。</summary>
        public int ControllerId { get; set; }

        /// <summary>true=卡片进堆叠（显示 CardUI）；false=效果进堆叠（显示半透明遮罩 + 角标 + 文本）</summary>
        public bool IsCard { get; set; }

        /// <summary>卡片型条目对应的卡实例（效果型可为 null）</summary>
        public CardInstance SourceCard { get; set; }

        /// <summary>效果型条目的文本描述（卡片型可为卡名）。**这是标题/占位语义**，不要塞长卡文。</summary>
        public string EffectText { get; set; }

        /// <summary>
        /// 【2026-11·堆叠区精确卡文】效果型条目要显示的**真实卡文**（服务端 `ToSnapshot` 计算后下发；
        /// 空＝回退 `EffectText`）。优先级：`Modes[ModeIndex].CardText` → `EffectData.CardText`
        /// → 来源卡整段卡文（玩家卡 `Effects` / 地区卡 `WinTriggerEffect`）→ `EffectText`。
        /// 单独成字段而不复用 `EffectText`：后者是"标题/占位"，被日志与旧逻辑复用，混用会污染语义。
        /// </summary>
        public string EffectCardText { get; set; }

        /// <summary>目标引用列表（用于绘制箭头）。每项保存可定位目标节点的信息。</summary>
        public List<StackTargetRef> Targets { get; set; } = new List<StackTargetRef>();

        // ============================================================
        // 结构化结算数据（数据驱动，便于未来服务器同步）
        // 结算执行方（TurnManager.ResolveEntry）按 ResolveKind 走对应分支。
        // ============================================================

        /// <summary>结算类型。决定 ResolveEntry 如何执行本条目。</summary>
        public ResolveKind Kind { get; set; } = ResolveKind.PlayToArea;

        /// <summary>结算负载：目标地区槽位 id（PlayToArea / Attachment 结附地区时使用）</summary>
        public string TargetAreaId { get; set; }

        /// <summary>
        /// 【K16·模式分支】本条选定的模式序号（`EffectData.Modes` 的下标；-1＝无模式分支）。
        /// 口径（用户 2026-09）：**打出时选定、付费之前**，选定后入堆叠**不可更改**；结算只执行该模式。
        /// </summary>
        public int ModeIndex { get; set; } = -1;

        /// <summary>
        /// 【NP02-E·2026-11-21】"**选择两项，你可以重复选择同一项**"的**按项**落点
        /// （`EffectData.ModePickCount &gt; 1` 时非空；空 ⇒ 走旧的单 <see cref="ModeIndex"/> 路径，行为不变）。
        ///
        /// 为什么不能复用 `ModeIndex`：它是单个 int，语义是"选择一项"；而这里要存**两项**（可重复）
        /// 且**每项各带一组目标**（CQ028② 的一项自身就是"目标地区 ＋ 墓地里的目标角色牌"两个目标）。
        ///
        /// 结算口径（用户 2026-11-21 Q6）：**按选项顺序逐项执行、逐项独立** ——
        /// 某一项目标丢失只让该项跳过，其余项照常
        /// （实现上复用 `EffectData.SequentialSlots` 的"逐动作跳过"语义，见 `TurnManager.ResolveMultiModePicks`）。
        /// </summary>
        public List<StackModePick> ModePicks { get => _modePicks.Value; set => _modePicks.Value = value; }

        /// <summary>
        /// 【秘密计划·2026-11-09 用户口径】本条以"**背面朝上**"方式打出（仅对 `SecretPlan` 计划卡有效）。
        /// 打出时选定（与 `ModeIndex` 同批，付费之前），结算到 `ResolveKind.Attachment` 分支时
        /// 才真正落到 `CardInstance.IsPlanFaceDown`。
        ///
        /// 【2026-11-30·用户裁定】入堆叠期间**对对手隐藏牌面**：`SnapshotFilter` 按座位把条目与区域载荷
        /// 一起脱敏，对手只拿到卡背；控制者（打出者）仍拿完整牌面。
        /// </summary>
        public bool PlayFaceDown { get; set; } = false;

        /// <summary>
        /// 【2026-11-30】**本客户端视角**下该条目牌面是否隐藏（由 `SnapshotFilter` 置位；单机恒 false）。
        /// true ⇒ 堆叠 UI 只画卡背，不提供卡面预览/悬停。
        /// </summary>
        public bool FaceDown { get; set; } = false;

        /// <summary>结算负载：目标卡 UID（Attachment 结附于卡 / 事务指向场上卡时使用，可为空）</summary>
        public string TargetCardUid { get; set; }

        /// <summary>
        /// 【K15·多目标】本条目选定的**全部目标卡 UID**（有序，与效果声明的槽位顺序一致）。
        /// 单目标条目可继续只用 <see cref="TargetCardUid"/>；多目标（`EffectData.TargetSlots`）时本列表为准，
        /// 且 `TargetCardUid` 取列表首项（兼容既有箭头绘制与联机快照）。
        /// </summary>
        public List<string> TargetCardUids { get => _targetCardUids.Value; set => _targetCardUids.Value = value; }

        /// <summary>
        /// 【K15·多目标】与 <see cref="TargetCardUids"/> **同序**的入栈版本号（D16 丢失判定逐目标比对：
        /// 任一目标版本号变化即判该目标丢失）。
        /// </summary>
        public List<int> TargetVersionIds { get => _targetVersionIds.Value; set => _targetVersionIds.Value = value; }

        /// <summary>
        /// 【DQ029 华盛顿 D．C．·2026-11-04 用户口径】**入堆叠时**逐位玩家选定的"从手中免费放置"选择
        /// （每人一条，按询问顺序；空＝没有任何玩家选择放置）。
        ///
        /// 为什么在这里：卡文"每位玩家**可以**各将一个角色或附属牌从其手中放置进场，并置于目标地区或结附于合法目标上"
        /// 是**取目标效果** ⇒ 目标必须在**入堆叠时**选定（对手才能看到并响应），结算只负责落地。
        /// 一个触发条目要承载两位玩家各自的一组目标，故单列成列表（`TargetCardUid`/`TargetAreaId` 只够一组）。
        ///
        /// 丢失判定不另造机制：结算时按 **D16 的同一套判据**复检 —— 手牌卡 `VersionId` 变化即"编号已变"、
        /// 放置目标地区 UID 在 `AreaManager` 里已不存在即"编号已变"，逐条独立跳过（见
        /// `EffectEngine.ResolveEachPlayerFreePlaceFromHand`）。
        /// </summary>
        public List<StackFreePlace> FreePlaceChoices { get => _freePlaceChoices.Value; set => _freePlaceChoices.Value = value; }

        /// <summary>结算负载：源卡 UID（卡片型固定等于 SourceCard.UID；效果型可空）</summary>
        public string SourceCardUid { get; set; }

        /// <summary>
        /// 【K24·玩家目标】本条目选定的**目标玩家号**（-1＝无玩家目标）。单目标效果用它；
        /// 多目标（含玩家槽）时以 <see cref="TargetPlayerIds"/> 为准，本字段取首个玩家槽的值。
        /// 与卡目标同口径：**入堆叠时锁定**，结算时不再重选。
        /// </summary>
        public int TargetPlayerId { get; set; } = -1;

        /// <summary>
        /// 【K24·玩家目标】本条目选定的**全部玩家槽目标**（按玩家槽对齐；留空槽写 -1）。
        /// 与 <see cref="TargetCardUids"/> 同一"按槽对齐"纪律（见 `MultiTargetSlots.SlotAlignedPlayerIds`）。
        /// </summary>
        public List<int> TargetPlayerIds { get => _targetPlayerIds.Value; set => _targetPlayerIds.Value = value; }

        /// <summary>
        /// 【XQ 批H5·2026-11-03】**打出时支付的"牌作额外费用"所牺牲的那张牌的 UID**（空＝本条目没有这种代价）。
        /// 用途：XQ050 电磁风暴「额外费用：牺牲一个资产 … X 为你所牺牲的资产的印刷费用」——
        /// 代价在**入堆叠之前**付清、结算时卡早已离场，故必须随条目把它带过去；
        /// 结算端在 `ResolveEntry` 的 `EventToGraveyard` 分支调 `EffectEngine.NoteCostProduct` 播种成
        /// "上一条动作产出的卡"，供 `ValueExpr="上一条动作卡:印刷费用"` 取 X。
        /// ⚠ 只在**结算前一刻**播种（不在 `PlayCard` 里登记）：牺牲角色会广播死亡触发，中介若有别的
        /// 跨动作取值效果先结算，会把这次"代价产出"提前消费掉（串值）。
        /// </summary>
        public string ExtraCostCardUid { get; set; }
        public int? ExtraCostPrintedCost { get; set; }

        /// <summary>
        /// 过程记忆：目标在堆叠期间是否"曾丢失"。只置位、不清位（即使目标后来恢复合法也不撤销），
        /// 对应规则"只要发生过丢失即算丢失"。由 TurnManager 订阅 OnCardStateChanged 扫描置位，
        /// 结算时与瞬间兜底 IsTargetLost 一同判定。新建时为 false。
        /// </summary>
        public bool TargetWasLost { get; set; }

        /// <summary>
        /// 目标入栈时的状态版本号（D16 丢失目标新方案）。入栈锁定目标时记录目标卡的 VersionId；
        /// 结算时若目标卡仍存在但 VersionId 与此值不同，即判"目标状态已变 → 丢失"。
        /// 由 BumpVersion（移动/翻面/控制者变化/子类别授予撤销等中枢）驱动，取代逐属性广播。
        /// </summary>
        public int TargetVersionId { get; set; } = -1;
        /// <summary>
        /// 【2026-10-29·JC105】**触发上下文卡**（`StackEffectInstance.TargetCardUid`：死亡触发＝刚死亡的角色）
        /// 死亡触发读取该次死亡完成时的版本，其它上下文仍沿用入栈时记录的版本。
        /// 结算时若该卡版本号已变（被移出墓地/回手/再翻面…）⇒ 效果丢失（不得把它从新位置取出再封印）。
        /// -1＝本条目没有上下文卡。
        /// </summary>
        public int ContextCardVersionId
        {
            get => StackEffect?.DeathVersion?.VersionId ?? _contextCardVersionId;
            set => _contextCardVersionId = value;
        }
        private int _contextCardVersionId = -1;

        /// <summary>
        /// 【S06·2026-11-14】**封印宿主的事件事实锁**（`StackEffectInstance.SealedHostLock` 的搬运副本）：
        /// UID ＋ 封印发生时的版本 ＋ 用途 ＋ 锁定点。JC100/JC110 的"该角色"只认它。
        /// 空/未锁定（旧条目、非封印事件）⇒ 结算仍读实时 `Source.SealedBy`（兼容路径）。
        /// </summary>
        public Script.Data.Effects.Contracts.LockedCardRef SealedHostLock { get; set; }

        /// <summary>
        /// 【S06 推广·2026-11-16】**结附宿主的事件事实锁**（入堆叠时 `Source.AttachedTo` 的 UID＋版本）：
        /// 动作主体写 `"结附宿主"`（"受此结附的角色"）的效果只认这个宿主，结算前复核 UID 与版本。
        ///
        /// 为什么需要（与封印宿主同源、机制不同）：`"结附宿主"` 原先在结算时**实时**读 `source.AttachedTo`
        /// （再兜底死亡快照 `AttachHostUidAtDeath`）。入堆叠后该附属被重新结附到另一个角色
        /// （XQ047「把本卡结附在另一个目标角色上」这类效果合法能改），旧条目就会把收益落到**新宿主**上。
        /// 附属自己的身份锁（`RequireSourceVersionUnchanged`）拦不住这件事：换宿主的是**宿主**，不是附属。
        ///
        /// 空/未锁定（旧条目、非附属来源、入堆叠时已无宿主如"牺牲本卡"代价）⇒ 结算仍走实时＋死亡快照的旧路径。
        /// </summary>
        public Script.Data.Effects.Contracts.LockedCardRef AttachHostLock { get; set; }

        /// <summary>
        /// 【XQ029·2026-11-19 用户口径】**入堆叠时"可选目标合法未选择"** 的显式事实。
        ///
        /// 与"已选择目标、之后丢失"是两种状态，结算时必须分开：
        ///  · true ⇒ 目标声明是 `Optional` 且当时确实没选（空墓地/玩家跳过）⇒ 只有"需要目标的那几段"
        ///    不执行，本卡自身那几段照常兑现；
        ///  · false ＋ 没有目标 ⇒ 仍按 `Lost`（"需要目标但已丢失 → 不结算"）。
        /// 记录在条目上（而不是结算时用 `Optional &amp;&amp; target == null` 现推）：入堆叠后目标消失
        /// 与"从未选择"在结算那一刻的现场完全一致，现场推不出来。
        /// </summary>
        public bool OptionalTargetSkipped { get; set; }

        /// <summary>是否已记录目标快照（目标存在且已锁定入栈时为 true；当前标记"已记录 TargetVersionId"）。</summary>
        /// <remarks>2026-08-11：原 TargetControllerSnapshot / TargetSubCategorySnapshot（目标侧属性快照）已删除——
        /// 目标自身的控制者/子类别变化由 D16 版本号方案覆盖（变化即 BumpVersion，结算比对 TargetVersionId 即可），
        /// 无需再维护方向性记忆快照。</remarks>
        public bool HasTargetSnapshot { get; set; } = false;

        /// <summary>入栈时【来源(自身)地区】快照，规则⑥"本地区"的唯一比较基准：
        /// 结算时来源或目标任一不在该地区即判丢失（争夺区内移动不刷版本号，必须靠本快照兜住）。</summary>
        public string SourceZoneDetailSnapshot { get; set; } = null;
        /// <summary>入栈时【来源控制者】快照，Friendly/Enemy 结算复检的比较基准（-1=未记录）。
        /// 用快照而非当前值：来源自身事后被夺控不改变入栈时已确定的敌我关系。</summary>
        public int SourceControllerSnapshot { get; set; } = -1;
        /// <summary>是否已记录来源快照（来源卡存在且已锁定入栈时为 true）。</summary>
        public bool HasSourceZoneSnapshot { get; set; } = false;

        /// <summary>结算负载（Kind=AreaWon）：被赢取地区的 UID</summary>
        public string WonAreaUid { get; set; }

        /// <summary>结算负载（Kind=AreaWon）：被赢取地区的槽位编号（1-based，用于升序与排序）</summary>
        public int WonAreaSlotIndex { get; set; }

        /// <summary>结算负载（Kind=AreaWon）：赢取该地区的玩家 ID</summary>
        public int WinnerId { get; set; }

        /// <summary>
        /// 【K1】本次触发事件携带的数量（`TriggerContext.ExtraInt`，如"本次弃牌的总张数"），-1 = 无。
        /// 由 `PushTriggerToStack` 从 `StackEffectInstance.EventAmount` 写入，结算时透传给
        /// `EffectEngine.ResolveEffect` 供动态值表达式 `事件数量` 求值。
        /// </summary>
        public int EventAmount { get; set; } = -1;

        /// <summary>本条发动实际支付的单张牺牲代价，保留该次死亡的身份、地区和控制者。</summary>
        internal DeathEventVersion PaidSacrifice { get; set; }
        internal ActivationCardPayment CardPayment { get; set; }

        /// <summary>【MSBQ01·MS-R01 裁定 B】离场宿主曾结附的「鲜血」附属及入墓后版本号快照。</summary>
        public System.Collections.Generic.List<Script.Data.Effects.LeftAttachedCardRef> LeftAttachedRefs { get; set; }

        /// <summary>
        /// 【NP40·2026-11-17】本次触发事件携带的**标志名**（`TriggerContext.ExtraString`；null＝无）。
        /// 由 `PushTriggerToStack` 从 `StackEffectInstance.EventMarker` 写入，结算时透传给
        /// `EffectEngine.TriggerContextMarker`，供 `CopyCounter` 的 `"$本次标志"` 读取。
        /// </summary>
        public string EventMarker { get; set; }

        /// <summary>结算负载（Kind=Trigger）：关联的入堆叠效果实例（含来源、目标、强制标记等运行时状态）。</summary>
        public StackEffectInstance StackEffect { get; set; }

        /// <summary>结算负载（Kind=Trigger）：新效果系统（EffectData）触发的直接承载。
        /// 非空时 ResolveEntry 的 Trigger 分支优先按其执行 EffectEngine.Instance.ResolveEffect（实现"效果入堆叠"）。
        /// 与 TriggerInstance 互斥，二者择一；新 JC 卡触发统一走本字段。</summary>
        public Script.Data.Effects.EffectData EffectDataEffect { get; set; }

        /// <summary>入栈时【来源卡版本号】快照（默认 -1=未记录）。仅当 EffectData.RequireSourceVersionUnchanged=true 时，
        /// 入栈记录来源卡 VersionId；结算时若来源卡 VersionId 已变（离场/翻面/进手牌等触发 BumpVersion），跳过结算。
        /// 争夺区→争夺区移动不 BumpVersion，故不影响此类效果。见 TurnManager.PushTriggerToStack / ResolveEntry。</summary>
        public int SourceVersionId { get; set; } = -1;

        /// <summary>
        /// 【K23/A57·激活类条目】true ＝ 本条目由**激活能力**入堆栈（`EffectEngine.PushActivationToStack`），
        /// 而非触发收集。
        ///
        /// 为什么要有这个标记：激活类能力的**次数上限已在"发动被接受"那一刻登记**
        /// （`EffectEngine.ActivateAbility`：`MarkAbilityUsedThisTurn/ThisGame`，语义＝"发动被接受即计数，
        /// 与结算是否成功无关"），因此 `TurnManager.ResolveEntry` 的 Trigger 分支**不得再检查/再登记一次**——
        /// 否则 `MaxUsesPerTurn/MaxUsesPerGame = 1` 的能力**首次结算就会被自己刚登记的计数判成"已达上限"而跳过**
        /// （实测缺陷：MSJC001 行动4 首发动即被跳过；JC031/JC032/JC069/JC093 同样受影响）。
        /// 触发类条目没有更早的登记点，故仍在结算前检查+登记（用于"同批次多条同源触发"只结算到上限）。
        /// </summary>
        public bool FromActivation { get; set; }
        internal string ActivationOrigin { get; init; }

        /// <summary>
        /// 可选钩子：结构化结算之外的特殊逻辑（预留接口，如复杂触发效果）。
        /// TurnManager.ResolveEntry 会优先执行本委托（若非空），否则走结构化分支。
        /// 注意：委托不可序列化，仅用于单机原型；联机时以结构化 Kind+负载为准。
        /// </summary>
        public System.Action OnResolve;

        public StackEntry() { }

        public StackEntry(int ownerId, CardInstance card)
        {
            OwnerId = ownerId;
            ControllerId = ownerId;
            IsCard = true;
            SourceCard = card;
            SourceCardUid = card?.UID;
            EffectText = card?.PlayerTemplate?.CardName ?? "未知卡";
            Kind = ResolveKind.PlayToArea;   // 默认：打出角色卡 → 放地区
        }

        public StackEntry(int ownerId, string effectText)
        {
            OwnerId = ownerId;
            ControllerId = ownerId;
            IsCard = false;
            EffectText = effectText;
            Kind = ResolveKind.Trigger;       // 默认：效果型视为触发/快速效果
        }
    }

    /// <summary>
    /// 堆叠条目结算类型。对应核心需求第七章"打出卡牌结算"与效果类型。
    /// 新增卡牌/效果种类时在此枚举加值 + TurnManager.ResolveEntry 加对应分支即可。
    /// </summary>
    public enum ResolveKind
    {
        /// <summary>打出角色/角色附属类卡：结算时放置于目标地区己方争夺区</summary>
        PlayToArea,
        /// <summary>打出事务卡：结算后置入墓地</summary>
        EventToGraveyard,
        /// <summary>打出附属卡：结算时结附于目标（预留，当前未实现附属系统）</summary>
        Attachment,
        /// <summary>打出任务/地区卡：结算时成为新地区（预留）</summary>
        NewArea,
        /// <summary>快速/触发效果：结算时执行其效果（当前仅文本占位）</summary>
        Trigger,
        /// <summary>暗藏者现身：快速能力，翻转并视作角色（预留）</summary>
        AmbushReveal,
        /// <summary>赢取地区：堆叠为空时由 AreaManager.TryStartAreaWin 入栈，步骤1~5带响应窗口结算</summary>
        AreaWon,
        /// <summary>地区双类别暗藏者付费现身，结算时恢复在落点地区的结附。</summary>
        AmbushRevealAreaAttachment,
        /// <summary>法术的独立效果复制，结算后不移动实体牌。</summary>
        SpellCopyEffect,
    }

    /// <summary>
    /// 【DQ029·2026-11-04】**一位玩家**在入堆叠阶段选定的"从手中免费放置"结果（数据载体）。
    ///
    /// 字段语义：
    ///  · <see cref="HandCardUid"/> ＝ 选中的**手牌**（"手牌的目标卡"）；
    ///  · <see cref="AreaUid"/> ＝ 放置目标地区（角色＝落点；附属＝结附的地区）；
    ///  · <see cref="HostCardUid"/> ＝ 结附到**卡**时的宿主卡（空＝结附地区 / 角色放置）；
    ///  · 两个 `*VersionId` ＝ 选择当时的 `CardInstance.VersionId`（D16 判据，结算时比对"编号是否已变"）。
    /// </summary>
    public class StackFreePlace
    {
        public int PlayerId { get; set; }
        public string HandCardUid { get; set; }
        public int HandCardVersionId { get; set; } = -1;
        /// <summary>放置目标地区 UID（角色落点 / 附属结附地区）；结附到卡时为空。</summary>
        public string AreaUid { get; set; }
        /// <summary>结附到**卡**时的宿主卡 UID；结附地区或角色放置时为空。</summary>
        public string HostCardUid { get; set; }
        public int HostVersionId { get; set; } = -1;

        public bool AttachToCard => !string.IsNullOrEmpty(HostCardUid);
    }

    /// <summary>
    /// 堆叠条目的目标引用。保存目标所属区域/槽位/卡UID，箭头层据此实时查询目标节点的全局中心点。
    /// </summary>
    public class StackTargetRef
    {
        /// <summary>堆叠目标引用种类：Card=指向卡实例 / Area=指向地区槽位 / Player=指向玩家区 /
        /// Hand=指向**某座位的手牌区**（"从手中拿一张"类效果：牌此时还在手牌里、对对手不可见，
        /// 指具体某张卡既指不准也泄露信息，所以只指手牌这一片区域）。
        /// 注意与 Enums.TargetKind（打出/效果目标的"目标种类"，规则层 14 值）区分——本枚举是数据层的引用存储类型。</summary>
        public enum RefKind { Card, Area, Player, Hand }

        public RefKind Kind { get; set; }
        /// <summary>目标卡 UID（Kind=Card 时有效）</summary>
        public string CardUid { get; set; }
        /// <summary>目标地区槽位编号（Kind=Area 时有效，由 ParseAreaSlotId 解析，失败时回退查 AreaUid）</summary>
        public int AreaSlotId { get; set; }
        /// <summary>目标地区 UID（Kind=Area 时有效；编号解析失败时用它直接查 AreaSlot）</summary>
        public string AreaUid { get; set; }
        /// <summary>目标玩家 ID（Kind=Player / Kind=Hand 时有效：Player 指玩家区中心，Hand 指该座位手牌区中心）</summary>
        public int PlayerId { get; set; }
        /// <summary>
        /// 【2026-11-05·箭头配色】**这一条目标由谁做出选择**（0＝未标注，回落条目的 `ControllerId`）。
        /// 绝大多数效果只有一位选择者（＝条目 `ControllerId`），但"每位玩家各选一次"类效果（DQ029）
        /// 一根条目里有多位选择者，箭头必须**按各自的选择者着色**（红方选的画红、蓝方选的画蓝），
        /// 否则会全部画成条目控制者的颜色。判定仍是唯一真源 `StackArrowColor`。
        /// </summary>
        public int Seat { get; set; }
    }

    /// <summary>
    /// 【NP02-E·2026-11-21】多模式条目里的**一项**：选中的模式下标 ＋ 该项按槽对齐的目标选择。
    /// 用于卡文"选择两项，你可以重复选择同一项"（CQ028 咒欲之门）。
    /// </summary>
    public class StackModePick
    {
        /// <summary>选中的模式下标（`EffectData.Modes` 的下标；两项可以相同 ＝"重复选择同一项"）。</summary>
        public int ModeIndex { get; set; } = -1;

        /// <summary>
        /// 该项的目标选择，**按该模式子效果（`EffectMode.Effect`）的 `TargetSlots` 对齐**；
        /// 无目标的分支为空列表。地区槽存地区 UID、卡槽存卡 UID
        /// （元素类型见 `Script.Manager.TargetChoice`，与多目标条目同一套形状）。
        /// </summary>
        public System.Collections.Generic.List<Script.Manager.TargetChoice> Choices { get; set; }
            = new System.Collections.Generic.List<Script.Manager.TargetChoice>();

        /// <summary>在打出前记录的各槽卡牌身份；地区/空槽使用 -1。</summary>
        public System.Collections.Generic.List<int> SelectedCardVersions { get; set; }
    }
}
