using Script.Enums;
using Script.Game.Entities;

namespace Script.Data.Effects
{
    /// <summary>
    /// 入堆叠效果的运行时实例（新系统）——承载"效果型堆叠条目"的来源/目标/标记等运行时状态。
    /// 命名说明：本类同时承载【触发类】（事件被动触发，如 EnterTrigger/UncoverTrigger/OnCombatWon）
    /// 与【激活类】（玩家主动发动，如 CharacterActivated/AttachmentActivated/CouncilActivated）两类效果——
    /// 二者均"效果入堆叠"（StackEntry.IsCard=false、Kind=Trigger），故以"Stack（入堆叠）"而非"Trigger（触发）"命名，
    /// 避免以偏概全。持续/静止效果（Continuous/Static）走 EffectEngine 注册表、不生成本实例；
    /// 事务打出（OnSorceryCast）走 ResolveSorcery 直接结算、也不生成本实例。
    /// 由 TriggerRegistry.HandleEvent（触发）/ EffectEngine.PushActivationToStack（激活）生成，
    /// 经 RunTriggerPhase 排序窗口 + 让过后入堆叠，由 ResolveStackTop 走 EffectEngine.Instance.ResolveEffect 结算。
    /// 旧系统 TriggerEffectData / ICardTriggerBehavior 已迁移删除，本类不再持有旧静态模板。
    /// </summary>
    public class StackEffectInstance
    {
#if GODOT_WEB
        // Web 模板连续两次 Guid.NewGuid() 会返回同值。仅在本页内分配触发实例编号，
        // 保持原有 32 位十六进制形式，不用作身份凭据。
        private static long _webTriggerSequence = System.DateTime.UtcNow.Ticks;
        internal static string NewTriggerUid()
            => System.Threading.Interlocked.Increment(ref _webTriggerSequence).ToString("x32");
#else
        internal static string NewTriggerUid() => System.Guid.NewGuid().ToString("N");
#endif

        internal SecretDuelReturn DuelShownReturn { get; set; }
        internal CoreAbilityTargetDeclaration CoreTargetDeclaration { get; set; }
        public StackEffectInstance CopyForAdditionalTrigger()
        {
            var copy = (StackEffectInstance)MemberwiseClone();
            copy.UID = NewTriggerUid();
            // 后续入栈选择会 Clear/Add，不能改动另一份触发的选择容器。
            copy.FreePlaceChoices = FreePlaceChoices == null
                ? new System.Collections.Generic.List<StackFreePlace>()
                : new System.Collections.Generic.List<StackFreePlace>(FreePlaceChoices);
            // 【S06】引用锁是可变对象：复制一份，避免两条触发共享同一实例后互相覆盖锁定点/版本。
            copy.SealedHostLock = SealedHostLock?.Clone();
            copy.AttachHostLock = AttachHostLock?.Clone();
            copy.SelectedTargetUids = SelectedTargetUids == null
                ? null
                : new System.Collections.Generic.List<string>(SelectedTargetUids);
            copy.SelectedTargetVersions = SelectedTargetVersions == null
                ? null
                : new System.Collections.Generic.List<int>(SelectedTargetVersions);
            copy.LeftAttachedRefs = LeftAttachedRefs == null
                ? null
                : new System.Collections.Generic.List<LeftAttachedCardRef>(LeftAttachedRefs);
            return copy;
        }
        /// <summary>运行时的唯一标识。</summary>
        public string UID { get; set; }

        /// <summary>Check required targets at the atomic commit, before this trigger can enter the order window.</summary>
        public bool CheckTargetsBeforeTriggerOrder { get; set; }

        /// <summary>触发来源卡实例。</summary>
        public CardInstance Source { get; set; }

        /// <summary>效果归属玩家（仅作元数据；分组弹窗以 ControllerId 为准）。</summary>
        public int OwnerPlayerId { get; set; }

        /// <summary>触发来源卡的控制者（D32 修正：窗口分组/弹窗归属以控制者为准，
        /// 不再按 OwnerPlayerId 分组，确保只有 Controller==P1 的 JC014 才推送给 P1）。</summary>
        public int ControllerId { get; set; }

        /// <summary>新系统（EffectEngine）触发数据引用：本触发由 EffectData 承载，
        /// PushTriggerToStack 据此写入 StackEntry.EffectDataEffect，由 ResolveStackTop 走新系统结算。</summary>
        public Script.Data.Effects.EffectData EffectDataRef { get; set; }

        /// <summary>全局触发序号，用于同时间触发的默认排序。</summary>
        public int TriggerTimestamp { get; set; }

        /// <summary>玩家已选择的场上目标卡 UID。</summary>
        public string SelectedTargetUid { get; set; }
        public int SelectedTargetVersion { get; set; } = -1;

        /// <summary>【BH019·触发多目标槽】入堆叠前选定的多目标卡 UID 列表与对应版本号（同序）。</summary>
        public System.Collections.Generic.List<string> SelectedTargetUids { get; set; }
        public System.Collections.Generic.List<int> SelectedTargetVersions { get; set; }

        /// <summary>【MSBQ01·MS-R01 裁定 B】本方角色离场时结附于其上的「鲜血」附属及入墓后版本号快照。</summary>
        public System.Collections.Generic.List<LeftAttachedCardRef> LeftAttachedRefs { get; set; }

        /// <summary>
        /// 【D10 WM057·2026-11-28】可选目标**合法但未选**（`TargetSpec.Optional` ＋ 空候选 / 玩家跳过）。
        /// 随 `PushTriggerToStack` 写进 `StackEntry.OptionalTargetSkipped`，结算时只跳过"依赖目标"的后段，
        /// 前面不需要目标的动作（如 `Curb`）照常兑现。
        /// 入堆叠**之前**这段是触发路径（与激活路径的 `optionalTargetSkipped` 局部量对称）。
        /// </summary>
        public bool OptionalTargetSkipped { get; set; }
        public int SourceVersionAtCollection { get; set; } = -1;
        public int ContextVersionAtCollection { get; set; } = -1;

        /// <summary>
        /// 【K16·模式分支·触发版】**触发**类"选择一项"（`EffectData.Modes`）所选模式下标（-1＝无模式/未选）。
        /// 与打出路径口径一致（**入堆叠时选定、入堆叠后不可更改**，见 §7.4b A5）：
        /// 由 `TurnManager.EnsureTargetThenPush*` 在入堆叠前经 `（已删除的）IGameUIHooks.PromptEffectMode`
        /// （联机＝`ChoiceRequest.Kind.SelectEffectMode`；无 UI 时确定性兜底第一个模式）选定，
        /// 再由 `PushTriggerToStack` 写入 `StackEntry.ModeIndex`，结算时只执行该模式的动作。
        /// </summary>
        public int ModeIndex { get; set; } = -1;

        /// <summary>
        /// 【K24·玩家目标】玩家已选择的**目标玩家号**（-1＝未选/无玩家目标）。
        /// 与 `SelectedTargetUid` 并列：触发类效果若以玩家为目标（`TargetSpec.Kind=Player`），
        /// 在触发入堆叠前经"独立选择窗口"选定后填入，`PushTriggerToStack` 写入 `StackEntry.TargetPlayerId`。
        /// </summary>
        public int SelectedPlayerId { get; set; } = -1;

        /// <summary>反应触发的固定上下文卡 UID（如"刚打出的卡"），区别于 SelectedTargetUid（玩家选择的目标）。
        /// 由 CollectTriggeredEffects 在收集时填入（contextCard.UID），结算时作为条件判定的上下文（如 PlayedSorcery）。</summary>
        public string TargetCardUid { get; set; }
        // 保留触发门禁实际检查的事件卡。与入栈目标分开，仅供权威端复核。
        internal string GateEventCardUid { get; init; }
        // 只保留通过触发门禁当时的事实，供离线核查。排序或等待选目标期间原牌可以换区。
        internal CardZone? GateSourceZone { get; init; }
        internal int GateSourceVersion { get; init; } = -1;
        internal bool GateDuelParticipant { get; init; }
        internal string GateEvent { get; init; }
        internal string GateOrigin => GateDuelParticipant ? "DuelShown" :
            EffectDataRef?.DeckLevelRegistration == true && GateEvent != null ? "DeckRegistered" : GateSourceZone?.ToString();
        public DeathEventVersion DeathVersion { get; set; }
        internal StackEntry CausePlay { get; set; }
        internal StackEntry CapturedSpellCopy { get; set; }

        /// <summary>该触发效果当前是否还有合法目标（用于过滤是否显示在排序窗口）。</summary>
        public bool HasValidTarget { get; set; } = true;

        /// <summary>对抗获胜方玩家 ID（"X对抗获胜"类触发：Strength/Investigation/Power 获胜者）。
        /// 由 TriggerRegistry.HandleEvent 收集时从 ctx.TriggeringPlayerId 填入（如 OnCombatWon 威名触发），
        /// 然后 PushTriggerToStack 写入 StackEntry.WinnerId，最终经 ResolveEffect(winnerId) 传给条件 WinnerIsSelf 判定。
        /// 命名规范：对应原始能力名 Strength/Investigation/Power（势力）三种对抗，本字段对三者通用。</summary>
        public int WinnerId { get; set; } = -1;

        /// <summary>触发事件关联的地区 UID（战斗地区/赢取地区；null/空 表示无地区）。
        /// 由 TriggerRegistry.HandleEvent 收集时从 ctx.TargetAreaId 填入（如 OnCombatWon 威名触发），
        /// 然后 PushTriggerToStack 写入 StackEntry.TargetAreaId，最终供条件 WinnerInSameArea 判定
        /// “胜者获胜地区 == 本触发卡所在地区”，从而让跨地区卡在收集阶段即不入栈。</summary>
        public string TargetAreaId { get; set; } = null;

        /// <summary>
        /// 【触发语义】**触发条件满足时，来源卡所在的地区 UID**（null/空=未快照，回退实时 `Source.ZoneDetailId`）。
        ///
        /// 存在意义：触发只看条件是否满足过，不看来源此刻场景。死亡触发（卡已进墓地）与"进场即死"的
        /// 进场触发在窗口打开时，来源卡的 `ZoneDetailId` 已为 null —— 若拿它当"本地区"基准，
        /// 需要选目标的此类触发会因"取不到本地区候选"而整条被丢弃。
        /// 因此由 `TriggerRegistry` 收集时从 `TriggerContext.SourceAreaAtTrigger` 填入，供
        /// `TurnManager.GetLocalZoneTargets`（取候选）与 `CaptureTargetSnapshot`（结算复检基准）使用。
        /// </summary>
        public string SourceAreaAtTrigger { get; set; } = null;

        /// <summary>
        /// 【K1】本次触发事件携带的数量（`TriggerContext.ExtraInt`；-1 = 无数量语义）。
        /// 由 `TriggerRegistry.HandleEvent` 收集时填入，`PushTriggerToStack` 写入 `StackEntry.EventAmount`，
        /// 结算时供动态值表达式 `事件数量` 求值（JC040「遏制X，X＝此次弃牌的数量」）。
        /// </summary>
        public int EventAmount { get; set; } = -1;

        /// <summary>
        /// 【NP40·2026-11-17】本次触发事件携带的**标志名**（`TriggerContext.ExtraString`；null＝无）。
        /// 由 `TriggerRegistry.HandleEvent` 在收集收口处统一盖章（只对 `OnMarkerPlaced` 盖），
        /// `PushTriggerToStack` 写入 `StackEntry.EventMarker`，结算时落到
        /// `EffectEngine.TriggerContextMarker`，供 `CopyCounter` 的 `"$本次标志"` 读取
        /// （CQ023「额外放置一个**相同类别**的指示物标志」——类别来自**事件**，不是宿主身上现存的那一种）。
        /// </summary>
        public string EventMarker { get; set; }

        /// <summary>
        /// 【DQ029·2026-11-04】**入堆叠阶段**逐位玩家选定的"从手中免费放置"结果（空＝未选/无此动作）。
        /// 由 `TurnManager.CollectFreePlaceChoicesAsync` 在**入堆叠之前**填好，`PushTriggerToStack` 原样
        /// 抄进 `StackEntry.FreePlaceChoices`；结算不再询问，只按它落地（含目标丢失复检）。
        /// </summary>
        public System.Collections.Generic.List<Script.Game.Entities.StackFreePlace> FreePlaceChoices { get; set; }
            = new System.Collections.Generic.List<Script.Game.Entities.StackFreePlace>();

        /// <summary>
        /// 【S06·2026-11-14】**封印宿主的事件事实锁**（`TriggerContext.SealedHostRef` 的搬运副本）。
        /// JC100/JC110 的"该角色"＝封印发生时的那个宿主；结算时按它复核 UID 与版本，
        /// 不符即失败（不回落来源、不重选新宿主）。空/未锁定 ⇒ 旧路径（实时读 `Source.SealedBy`）。
        /// </summary>
        public Script.Data.Effects.Contracts.LockedCardRef SealedHostLock { get; set; }

        /// <summary>
        /// 【S06 推广·2026-11-16】**结附宿主的事实锁**：入堆叠时 `Source.AttachedTo` 的 UID＋版本。
        /// 与 `SealedHostLock` 同一形态、不同事件：动作主体 `"结附宿主"`（"受此结附的角色"）只认这个宿主。
        /// 入堆叠时已无宿主（未结附／"牺牲本卡"代价已先付）⇒ 不锁定，结算走实时＋死亡快照的旧路径。
        /// </summary>
        public Script.Data.Effects.Contracts.LockedCardRef AttachHostLock { get; set; }

        /// <summary>是否需要目标。</summary>
        /// <remarks>
        /// 新系统（EffectDataRef 承载）：
        ///   - 仅当显式 IsAreaTarget（机动/取地区目标）且 EffectData.Target.NeedsSelection==true 时才需要选目标；
        ///   - 普通反应触发（如 XG01 抽牌）即使 EffectData.Target 缺省 NeedsSelection=true，也不应被误判为需要目标而跳过入栈。
        /// </remarks>
        public bool RequiresTarget => IsAreaTarget && EffectDataRef?.Target?.NeedsSelection == true;

        /// <summary>新系统地区目标标记：当机动（ManeuverTrigger）取"目标地区"时置 true，
        /// 驱动 PushTriggerToStack 把 SelectedTargetUid 写入 entry.TargetAreaId，
        /// 并驱动 Arena.RequestTargetSelection 以"地区槽位高亮"模式开选目标窗口。</summary>
        public bool IsAreaTarget { get; set; }

        /// <summary>是否需要选地区目标（新系统地区目标语义），等价于 IsAreaTarget，供 Arena 判定。</summary>
        public bool NeedsAreaTarget => IsAreaTarget;

        /// <summary>
        /// 【XQ 批I·2026-11-02】**本次结算实际生效的目标声明**：模式分支（`ModeIndex >= 0`）且该模式**自带**
        /// 目标声明时取模式内的；否则取卡级 `EffectData.Target`。
        ///
        /// 为什么需要它：模式内自带目标（XQ018「在目标角色**或**附属上放置或移除一个时间标志」）此前只有
        /// **打出**路径会取到（`BeginModeCardPlay` 系列按模式取目标），而**触发**路径的"要不要选目标 / 候选是谁"
        /// 读的是**卡级** `EffectData.Target` ⇒ 卡级为了二选一只能写 `Kind=None`，于是判定成"不需要选目标"，
        /// 结算时 target 为空、动作里的 `"目标"` 静默回落到**来源卡**（XQ018 实测：移除模式把计时人自己当目标，
        /// 日志 `RemoveCounter：「时间标志」在 计时人 上只有 0 个`）。
        ///
        /// 模式未声明目标时继承父能力；模式显式声明无目标时，按该模式结算。
        /// </summary>
        public TargetSpec EffectiveTarget => EffectDataRef?.TargetFor(ModeIndex);

        /// <summary>
        /// 【2026-11】条目名（触发排序窗 `ChoiceRequest.OptionLabels` 的来源）。
        /// 旧实现恒取 `EffectId` ⇒ 排序窗里显示成 `JC031_1_DiscardOnDeck` 这样的内部编号，玩家看不出是哪张卡。
        /// 现改为**来源卡卡名**，取不到卡名才回退 `EffectId`（口径见 `EffectDisplayText.EntryName`）。
        /// 注意：本字段仅用于**展示**；日志/身份判定一律用 `UID` 或 `Source.UID`，不要靠本字段做匹配。
        /// </summary>
        public string DisplayName => EffectDisplayText.EntryName(EffectDataRef, Source);

        /// <summary>
        /// 【2026-10-20】可读文本（触发排序窗 `ChoiceRequest.OptionTexts` 的来源）。
        /// 【2026-11】与堆叠区**共用同一优先级**（`EffectDisplayText.CardText`）：
        /// `Modes[ModeIndex].CardText` → `EffectData.CardText` → 来源卡整段卡文（去 FAQ）
        /// → `FaqNote` → `"&lt;来源卡名&gt;·效果"` 占位。
        /// 为什么保留 `FaqNote` 这一级：部分旧卡只写了 FAQ 摘要没写 CardText，它比占位句有信息量。
        /// </summary>
        public string DisplayText
        {
            get
            {
                string precise = EffectDisplayText.CardText(EffectDataRef, ModeIndex, Source);
                if (!string.IsNullOrEmpty(precise)) return precise;
                string faq = EffectDataRef?.FaqNote;
                if (!string.IsNullOrEmpty(faq)) return faq;
                return EffectDisplayText.PlaceholderText(Source);
            }
        }

        public override string ToString()
            => $"StackEffect[{UID}] {DisplayName} owner={OwnerPlayerId} areaTarget={IsAreaTarget} target={SelectedTargetUid}";
    }
}
