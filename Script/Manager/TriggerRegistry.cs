using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Manager;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 触发匹配器（监听总线模式）：取代原 TurnManager 中分散的
    /// CollectTriggeredEffects / CollectManeuverTriggers。
    /// 职责：在 GameEvent 到达时，遍历场上卡 → 匹配 event↔EffectTiming 映射 + 条件判定
    /// → 生成 StackEffectInstance → 交回 TurnManager.RunTriggerPhase（既有排序窗口/入栈/让过流程）。
    /// 规则（与原 Collect 方法完全一致）：
    ///  1. 仅 CurrentZone==AreaZone 的卡可作触发源；
    ///  2. 触发按来源卡控制者(ControllerId)归属；
    ///  3. 收集后走 RunTriggerPhase 标准流程。
    ///
    /// 上下文取用约定（见 TriggerContext 注释）：
    ///  - 条件判定用 ctx.EffectiveContextCard（ContextCard 缺省回落 SourceCard）；
    ///  - 入栈目标/箭头只用 ctx.ContextCard（不回落，避免误指向引发者自身）；
    ///  - ctx.TriggeringPlayerId 供敌我向条件使用（-1 表示系统事件，如 PreCombat）。
    /// 【MVC 收口】原 static class → 实例：GetAllInstances/RunTriggerPhase/
    /// PushTriggerForCard 改为实例属性，由 TurnManager 初始化时注入；实例随 Composition Root 创建/释放。
    /// </summary>
    public class TriggerRegistry
    {
        private readonly GameEventBus _bus;

        /// <summary>显式注入的 EffectEngine 引用（静态单例治理：核心逻辑不再依赖 EffectEngine.Instance）。</summary>
        public Script.Manager.EffectEngine EffectEngineRef { get; set; }
#if DEBUG
        [System.ThreadStatic] internal static System.Action<StackEffectInstance> OnTestCollected;
#endif

        /// <summary>未显式注入时回退静态 Instance（向后兼容）。</summary>
        private Script.Manager.EffectEngine EE => EffectEngineRef ?? Script.Manager.EffectEngine.Instance;

        public TriggerRegistry(GameEventBus bus)
        {
            _bus = bus;
            // 总线分发：GameEventBus.Emit → 本类 HandleEvent（构造时即完成订阅，无需外部 SetDispatch）
            _bus.SetDispatch(HandleEvent);
        }

        // ---- 由 TurnManager 初始化时注入（实例属性，避免静态类直接依赖单例，方便测试） ----
        public Func<IReadOnlyList<CardInstance>> GetAllInstances { get; set; }
        public Action<List<StackEffectInstance>> RunTriggerPhase { get; set; }

        /// <summary>
        /// 进场/现身触发的入栈委托（无排序窗口，直接入堆叠）。
        /// 参数：(来源卡, 时机, 上下文卡UID)。
        /// </summary>
        public System.Action<CardInstance, EffectTiming, CardInstance> PushTriggerForCard { get; set; }

        /// <summary>
        /// 【JC124·构筑级全局触发】收集器（由装配层注入 `DeckLevelTriggerRule.Collect`）：
        /// 在**常规场上实例扫描之后**调用，把"只要在开局卡组里就生效"的触发（与来源卡当前身处何处无关）
        /// 合成出来并**并入同一批收集结果**（走完全相同的触发管线：排序窗口 → 入堆叠 → 让过 → 结算）。
        /// </summary>
        public Func<EffectTiming, TriggerContext, EffectEngine, List<StackEffectInstance>> DeckLevelCollector { get; set; }
        internal Func<int, CardInstance> CoreAreaEffectSource { get; set; }

        /// <summary>
        /// 【2026-09 修复·JC043】**"没有合法目标的效果不得加入触发排序窗口"**：
        /// 收集阶段的前置判定（由 `TurnManager` 注入，复用 `GetTargetUidsForSpec` / `PlayerTargetPool`
        /// 等**同一套候选枚举**，不新增第二套规则）。返回 `false` ⇒ 该触发**不收集**
        /// （于是不进排序窗、不入堆叠）。未注入时视为"恒有目标"（行为与既有实现一致）。
        ///
        /// 用户实测："JC043 效果场上没有合法目标也在触发排序窗口中显示了，没有合法目标不能加入触发排序窗口"。
        /// </summary>
        public Func<CardInstance, EffectData, TriggerContext, bool> HasLegalTargetsForTrigger { get; set; }

        /// <summary>
        /// 【秘社·2026-10 用户口径·MSJC016】**秘社卡的"首个准备步骤触发"**收集器身份标记：
        /// 由 `TurnManager` 在首个准备步骤（`TurnCount == 1`）**一次性**置真，其余时间恒假。
        /// 用途：秘社触发（`CouncilTemplate.TurnStartEffectList`）是"在**第一个**回合的准备步骤开始时"
        /// 才成立的一次性时机，而 `OnTurnStarted` 每回合都广播 ⇒ 不能按"时机命中"就收集，
        /// 必须额外问一句"这一回合算不算第一个"（判定权在 Controller，本类只消费结论）。
        /// </summary>
        public Func<bool> ShouldCollectCouncilTurnStart { get; set; }

        /// <summary>
        /// 【秘社·2026-10 用户口径·MSJC016】把**秘社卡**的首个准备步骤触发**合成**为
        /// `StackEffectInstance` 并并入本批收集结果 —— 于是它走的是**与普通触发完全相同**的管线
        /// （触发排序窗口 → 玩家确认 → 入堆叠 → 双方让过 → `ResolveStackTop` 结算），
        /// 而不是"收集阶段直接 `ResolveEffect` 结算"。
        /// 用户原文："MSJC016 触发效果是第一个准备步骤触发，**需要入堆叠**，现在没有入堆叠直接结算了"。
        ///
        /// 为什么必须在这里合成：秘社的触发列表挂在 `CouncilTemplate.TurnStartEffectList`，
        /// 而上面的实例扫描只读 `PlayerTemplate.EffectDataList` ⇒ 秘社触发**天然扫不到**。
        /// 时机门禁＝效果自身的 `Timing == 本次事件时机`；一次性门禁＝`ShouldCollectCouncilTurnStart`。
        /// </summary>
        private void CollectCouncilTurnStartTriggers(EffectTiming timing, TriggerContext ctx,
            List<StackEffectInstance> collected)
        {
            if (timing != EffectTiming.OnTurnStarted) return;                  // 目前只有"准备步骤开始"这一种秘社触发
            if (ShouldCollectCouncilTurnStart?.Invoke() != true) return;       // 非"第一个回合的准备步骤"⇒ 不收集
            var councils = CouncilZoneCards?.Invoke();
            if (councils == null || councils.Count == 0) return;
            foreach (var council in councils)
            {
                if (council == null) continue;
                var list = council.CouncilTemplate?.TurnStartEffectList;
                if (list == null) continue;
                foreach (var e in list)
                {
                    if (e == null || e.Timing != timing) continue;
                    collected.Add(new StackEffectInstance
                    {
                        UID = StackEffectInstance.NewTriggerUid(),
                        Source = council,
                        OwnerPlayerId = council.ControllerId,
                        ControllerId = council.ControllerId,
                        EffectDataRef = e,
                        TargetCardUid = EventCardUidFor(e, ctx),
                        HasValidTarget = true,
                        IsAreaTarget = false,
                        EventAmount = ctx?.ExtraInt ?? -1,
                        WinnerId = ctx?.TriggeringPlayerId ?? -1,
                        TargetAreaId = ctx?.TargetAreaId,
                        SourceAreaAtTrigger = ctx?.SourceAreaAtTrigger,
                    });
                    GD.Print($"[Trigger] 秘社首个准备步骤触发收集（入堆叠）：{council.CouncilTemplate?.CardName} " +
                             $"→ {e.EffectId}（控制者=P{council.ControllerId}）");
                }
            }
        }

        /// <summary>
        /// 【LC 秘社批1·2026-11-08·MSLC02】**秘社卡的"事件型触发"**收集器（与 `TurnStartEffectList` 分工不同）。
        ///
        /// 背景：`TurnStartEffectList` 只承担"**第一个**回合的准备步骤"这一**一次性**时机，
        /// 门禁里有 `ShouldCollectCouncilTurnStart`（只在那一个回合为真）⇒ 任何**每回合都会发生**的
        /// 秘社触发（如 MSLC02 加利福尼亚猎团「触发：当你…赢取一个地区时，你可以支付1，若你如此做，则抓一张牌」）
        /// 若挂在那个列表里会被这道门禁**永久挡掉**（表现为"卡文写着有触发，实际从不结算"）。
        ///
        /// 本收集器读的是 `CouncilTemplate.StaticEffectList` 里**时机命中本次事件**的条目：
        ///  · `Timing == 本次事件时机`（如 `OnAreaWon`）；
        ///  · `CouncilStatic == null`（`CouncilStatic` 是"持续授予"通道，由
        ///    `EffectEngine.ReevaluateCouncilStaticGrants` 消费，不能被当成触发重复入堆叠）；
        ///  · `Actions` 非空（没动作的条目没有任何可结算内容）。
        ///
        /// 归属：`ControllerId`＝秘社的**控制者**（秘社触发只为它自己的控制者成立），
        /// 目标/地区/获胜方一律照抄事件上下文，与玩家卡触发同一条管线
        /// （排序窗口 → 入堆叠 → 双方让过 → 结算），不另开捷径。
        /// </summary>
        private void CollectCouncilEventTriggers(EffectTiming timing, TriggerContext ctx,
            List<StackEffectInstance> collected)
        {
            var councils = CouncilZoneCards?.Invoke();
            if (councils == null || councils.Count == 0) return;
            foreach (var council in councils)
            {
                if (council == null || council.CouncilTemplate == null
                    || CannotObserveHeadquarters(timing, ctx, council.EffectiveControllerId)) continue;
                var list = council.CouncilTemplate.StaticEffectList;
                if (list == null || list.Count == 0) continue;
                foreach (var e in list)
                {
                    if (e == null || e.Timing != timing) continue;
                    if (e.CouncilStatic != null) continue;                    // 持续授予通道，不是触发
                    if (e.Actions == null || e.Actions.Count == 0) continue;  // 没有可结算动作
                    if (e.RequireLeftWithAttachedBlood && (ctx?.LeftAttachedBloodRefs == null || ctx.LeftAttachedBloodRefs.Count == 0))
                        continue;
                    var eventCard = EventCardFor(e, ctx);
                    if (!MatchesEventCardGate(e, council, eventCard, ctx)) continue;
                    if (e.Condition != null && EE?.EvaluateCondition(e.Condition.Predicate, council,
                            eventCard, eventCard, ctx?.TriggeringPlayerId ?? -1,
                            ctx?.TargetAreaId, e.Condition.Param) != true) continue;
                    collected.Add(new StackEffectInstance
                    {
                        UID = StackEffectInstance.NewTriggerUid(),
                        Source = council,
                        OwnerPlayerId = council.ControllerId,
                        ControllerId = council.ControllerId,
                        EffectDataRef = e,
                        TargetCardUid = EventCardUidFor(e, ctx),
                        HasValidTarget = true,
                        IsAreaTarget = false,
                        EventAmount = ctx?.ExtraInt ?? -1,
                        WinnerId = ctx?.TriggeringPlayerId ?? -1,
                        TargetAreaId = ctx?.TargetAreaId,
                        SourceAreaAtTrigger = ctx?.SourceAreaAtTrigger,
                        LeftAttachedRefs = ctx?.LeftAttachedBloodRefs != null
                            ? new List<LeftAttachedCardRef>(ctx.LeftAttachedBloodRefs)
                            : null,
                    });
                    GD.Print($"[Trigger] 秘社事件触发收集（入堆叠）：{council.CouncilTemplate?.CardName} → {e.EffectId}"
                             + $"（时机={timing}, 控制者=P{council.ControllerId}）");
                }
            }
        }

        /// <summary>秘社区卡实例（按玩家 1/2）——由 `TurnManager` 注入（Region/Zone 真相源在 ZoneManager）。</summary>
        public Func<List<CardInstance>> CouncilZoneCards { get; set; }        /// <summary>走排序窗口（RunTriggerPhase）的时机集合。</summary>
        /// 注意：进场触发(EnterTrigger)/现身触发(UncoverTrigger) 现已统一走 RunTriggerPhase 排序窗口
        /// （需求：触发效果收集后先经玩家排序窗口确认，再依次入堆叠，而非直接入栈）；
        /// 直接入栈时机集合（无排序窗口，经 PushTriggerForCard 委托）。
        /// 注意：当前设计下进场/现身触发不再走此快捷路径——TurnManager 已废弃 PushTriggerForCard
        /// （见 TurnManager 注释），进场/现身触发统一经 RunTriggerPhase（含选目标 EnsureTargetThenPush，
        /// 如 JC002 选本地区角色），详见 D39 修正说明。此集合保留为空以兼容潜在专用时机。
        private readonly HashSet<GameEvent> DirectPushEvents = new()
        {
        };

        /// <summary>
        /// GameEvent ↔ EffectTiming 映射。新增触发时机时，在此追加一行即可
        /// （前提：对应的 EffectTiming 与 GameEvent 值都已存在）。
        /// 每行右侧注释标明该时机的触发语义，便于后续维护者一目了然"这个映射对应什么触发"。
        /// 注意：映射登记 ≠ 已触发。业务点必须调用 GameEventBus.Emit(对应事件) 才会真正广播；
        ///      未 Emit 的事件即使在此登记，也不会有任何卡响应（属"结构就绪、触点待接"状态）。
        /// </summary>
        private readonly Dictionary<GameEvent, EffectTiming> EventToTiming = new()
        {
            // —— 已启用且业务点已 Emit 的时机 ——
            { GameEvent.OnCardPlayed,  EffectTiming.OnCardPlayed },   // 反应：任意卡被打出时（如 XG01 打出事务牌抓牌）
            { GameEvent.ManeuverTrigger, EffectTiming.ManeuverTrigger },// 机动：对抗前优先权窗口（玩家可选，非强制）
            { GameEvent.EnterTrigger,    EffectTiming.EnterTrigger },   // 进场：卡进入争夺区/场上（直接入栈，无排序窗口）
            { GameEvent.UncoverTrigger,  EffectTiming.UncoverTrigger }, // 现身：暗藏→公开（D37+：触点由 CardManager.RevealCard Emit，与 EnterTrigger 一并广播）
            { GameEvent.OnTurnEnded,   EffectTiming.OnTurnEnded },    // 回合结束：结束步骤广播（DoCleanup 已 Emit）

            // —— 2026-08-05 补全批次：枚举与映射已就绪，触点 Emit 见各 EffectTiming 注释【待接】 ——
            { GameEvent.OnCardDied,    EffectTiming.OnCardDied },     // 反应：卡进墓地死亡时（触点 CardManager.HandleInstanceDeath）
            { GameEvent.OnAreaWon,     EffectTiming.OnAreaWon },      // 触发：地区被赢取时（触点 AreaManager.ResolveAreaWon）
            { GameEvent.OnTaskAreaWon, EffectTiming.OnTaskAreaWon },
            { GameEvent.OnCoreAbilityInvoked, EffectTiming.OnCoreAbilityInvoked },
            { GameEvent.OnStrikeStacked, EffectTiming.OnStrikeStacked },
            { GameEvent.OnTurnStarted, EffectTiming.OnTurnStarted },  // 触发：回合开始/准备步骤（触点 TurnManager.NextTurn）
            { GameEvent.OnDraw,        EffectTiming.OnDraw },         // 反应：抓牌动作完成时（触点 EffectEngine.Instance.Draw）
            { GameEvent.OnDiscard,     EffectTiming.OnDiscard },      // 触发：手牌弃置时（触点 HandManager/EffectEngine.Instance.Discard）
            { GameEvent.OnMarkerPlaced,EffectTiming.OnMarkerPlaced }, // 触发：指示物放置时（触点 E4-#1 放置原语）
            { GameEvent.OnTapped, EffectTiming.OnTapped },
            { GameEvent.OnInspected, EffectTiming.OnInspected },
            { GameEvent.OnDestroyed, EffectTiming.OnDestroyed },
            // 【2026-11-28·NP65】成为目标：触点＝`TurnManager.PlayCard` 入栈后（逐卡目标各一次）
            { GameEvent.OnBecomeTarget, EffectTiming.OnBecomeTarget },
            { GameEvent.OnFirstSecretDuelEnded, EffectTiming.OnFirstSecretDuelEnded },
            { GameEvent.OnSealed,      EffectTiming.OnSealed },       // 触发：卡被封印时（触点 D15 封印系统）
            { GameEvent.OnEnterGraveyard, EffectTiming.OnEnterGraveyard }, // 【转生】进入墓地时（触点 ZoneManager.MoveToGraveyard ＝唯一出口）
            { GameEvent.OnDeckCardsEnteredGraveyard, EffectTiming.OnDeckCardsEnteredGraveyard }, // 【CQ-F02·NP09】牌库入墓批次触发
            { GameEvent.OnAttached, EffectTiming.OnAttached }, // 【BQ 批4A·BQ030】附属结附落地触发（触点 ZoneManager.AttachAndRegister）
            { GameEvent.OnLeaveGraveyard, EffectTiming.OnLeaveGraveyard }, // 【JZ 批 I】离开墓地时（触点 ZoneManager.RemoveFromAllZones ＝所有区域移动的唯一出口）
            { GameEvent.OnMove,        EffectTiming.OnMove },         // 触发：场上移动/位置变更时（触点移动原语）
            { GameEvent.OnCounter,     EffectTiming.OnCounter },     // 反应：卡/效果被终止(Counter)时（触点 E6-TODO 反制原语；关联 T9/D-2）
            { GameEvent.OnCardLeft,    EffectTiming.OnCardLeft },    // 触发：非死亡离场时（回手/封印移除等；触点离场判定）
            { GameEvent.OnCombatWon,   EffectTiming.OnCombatWon },   // 触发：战斗对抗获胜时（触点 CombatManager.ResolveWinner → TriggerEmitPoints.OnCombatWon；条件 CombatWinnerIsSelf）
            { GameEvent.OnPowerCombatEnded, EffectTiming.OnPowerCombatEnded }, // 【P3】触发：势力对抗结束时（触点 CombatManager 势力分支 → TriggerEmitPoints.PowerCombatEnded；声望用）
            { GameEvent.OnInvestigationWon, EffectTiming.OnInvestigationWon }, // 【P3】触发：调查对抗获胜时（触点 CombatManager 调查分支 → TriggerEmitPoints.OnInvestigationWon；条件 WinnerIsSelfInSameArea）
            { GameEvent.OnLatent,      EffectTiming.OnLatent },        // 【P3】触发：本卡被潜伏/翻面为暗藏者时（触点装配层 CovertChanged → TriggerEmitPoints.OnLatent；自身语义）
            { GameEvent.OnSecretDuelWon,   EffectTiming.OnSecretDuelWon },    // 【隐秘对抗】分出胜者时（触点 EffectEngine.SecretDuel 奖励落地后）
            { GameEvent.OnSecretDuelEnded, EffectTiming.OnSecretDuelEnded },  // 【隐秘对抗】结束（含平手；触点同上、展示牌回底前）
            { GameEvent.OnSecretDuelEndingBeforeShownReturn, EffectTiming.OnSecretDuelEnded },
            { GameEvent.OnDamaged, EffectTiming.OnDamaged },  // 【LC 批B5】受伤（触点 CardManager.DealDamageToInstance 写伤害后）
            { GameEvent.OnTrauma,  EffectTiming.OnTrauma },   // 【LC 批B5】受创伤（同上；与伤害互斥）
        };

        /// <summary>
        /// 记录收集时的来源和宿主版本。事件卡由 EventCardFor 区分进场者与宿主。
        /// </summary>
        private static void CaptureTriggerIdentity(StackEffectInstance trigger)
        {
            var source = trigger.Source;
            if (source == null) return;
            trigger.SourceVersionAtCollection = source.VersionId;
            if (source.AttachedTo != null)
                trigger.AttachHostLock = LockedCardRef.Lock(source.AttachedTo, LockPurpose.AttachHost, "TriggerCollection");
        }

        private static readonly EffectData ShieldTrigger = new()
        {
            EffectId = "Keyword_Shield_Targeted",
            CardText = "强制触发：移除一枚护盾标志，尝试终止令本卡成为目标的敌方卡牌或能力。",
            Timing = EffectTiming.OnBecomeTarget,
            TriggerCovertMode = CovertTriggerMode.Either,
            Forced = true,
            RequireSourceVersionUnchanged = true,
            Actions = new Godot.Collections.Array<EffectAction>
            {
                new() { Verb = ActionVerb.SpendShieldToTerminateCause },
            },
        };

        private static bool CannotObserveHeadquarters(EffectTiming timing, TriggerContext ctx, int listener)
            => timing is EffectTiming.OnEnterGraveyard or EffectTiming.OnLeaveGraveyard or EffectTiming.OnDeckCardsEnteredGraveyard
                && ctx?.SourceZoneAtTrigger == CardZone.HeadquartersZone && ctx.TriggeringPlayerId != listener;

        internal static bool KeepsCovertShieldSourceFaceHidden(StackEntry entry)
            => ReferenceEquals(entry?.EffectDataEffect, ShieldTrigger) && entry.StackEffect?.Source?.IsCovert == true;

        internal void CollectShieldTriggers(StackEntry cause, int caster, IEnumerable<CardInstance> targets)
        {
            if (RunTriggerPhase == null || caster is not (1 or 2)) return;

            var collected = new List<StackEffectInstance>();
            foreach (var card in targets)
            {
                if (card == null || card.IsPlanFaceDown || card.EffectiveControllerId == caster) continue;
                if (card.CurrentZone is not (CardZone.AreaZone or CardZone.AttachedZone)) continue;
                if (CardManager.MapInstanceToTargetKind(card) is not (TargetKind.Character or TargetKind.Attachment or TargetKind.Covert)) continue;
                if (!card.Counters.TryGetValue(GameMarkers.Shield, out int amount) || amount <= 0) continue;
                if (EE?.IsAbilityLocked(card, "触发") == true)
                {
                    var locker = EE.FindAbilityLockSource(card, "触发");
                    GD.Print($"[Trigger] ⛔ {card.PlayerTemplate?.CardName} 跳过护盾触发："
                           + $"本地区「触发」能力被『{locker?.PlayerTemplate?.CardName ?? "?"}』封锁（地区 {card.ZoneDetailId}）");
                    continue;
                }

                collected.Add(new StackEffectInstance
                {
                    UID = StackEffectInstance.NewTriggerUid(),
                    Source = card,
                    OwnerPlayerId = card.EffectiveControllerId,
                    ControllerId = card.EffectiveControllerId,
                    EffectDataRef = ShieldTrigger,
                    SourceVersionAtCollection = card.VersionId,
                    SourceAreaAtTrigger = card.ZoneDetailId,
                    CausePlay = cause,
                    HasValidTarget = true,
                });
            }
            if (collected.Count > 0) RunTriggerPhase(collected);
        }

        // 附属进场时 SourceCard 是附属，ContextCard 是宿主。自身进场能力可以引用宿主，
        // 旁观进场的筛选、条件与事件卡锁定都应使用实际进场者。
        private static CardInstance EventCardFor(EffectData data, TriggerContext ctx)
            => data?.Timing == EffectTiming.EnterTriggerOther
                ? ctx?.SourceCard ?? ctx?.ContextCard
                : ctx?.EffectiveContextCard;

        private static string EventCardUidFor(Script.Data.Effects.EffectData data, TriggerContext ctx)
            // 正常进场广播把进场者放在 SourceCard。旁观效果明确引用“触发卡”时也要
            // 把它和收集时的版本保存到上下文，不把无目标授予改成指定目标。
            => data != null && (data.TargetIsEventCard ||
                data.Timing == EffectTiming.EnterTriggerOther &&
                data.Actions?.Any(a => a?.Verb == ActionVerb.Gain && a.Args?.ElementAtOrDefault(2) == "触发卡") == true)
                ? (EventCardFor(data, ctx)?.UID ?? "")
                : (ctx?.ContextCard?.UID ?? "");

        private bool IsGrantedTriggerLocked(CardInstance card, string keyword)
        {
            var locker = EE?.FindAbilityLockSource(card, "触发");
            if (locker == null) return false;
            GD.Print($"[Trigger] ⛔ {card.PlayerTemplate?.CardName} 跳过运行期授予的【{keyword}】触发："
                   + $"本地区「触发」能力被『{locker.PlayerTemplate?.CardName}』封锁（地区 {card.ZoneDetailId}）");
            return true;
        }

        /// <summary>
        /// 【触发目标地区扩写·2026-11-11 用户裁定"可以扩写"】该效果是否需要**选一个地区目标**。
        ///
        /// 背景：`StackEffectInstance.IsAreaTarget` 原先只有机动词条（`ManeuverTrigger`）一条来源，
        /// 于是"触发：每当…时，在**目标已毁灭地区**上放置一个本方势力标志"（JZ034-3）这类
        /// **触发效果里带地区目标**的卡文根本写不出来——收集出来的条目 `IsAreaTarget=false`，
        /// `RequiresTarget` 恒 false，`SelectedTargetUid` 永远拿不到地区，结算时落到"来源所在地区"。
        ///
        /// 判据（三条任一即可，都是**显式声明**，不看卡文中文）：
        ///  · `EffectData.NeedsAreaTarget`（附属/效果自己声明要另选一个地区，如 JZ004「另一个地区」）；
        ///  · `Target.Kind == TargetKind.Area`（目标大类就是地区）；
        ///  · `Target.KindAlt == TargetKind.Area`（"角色**或**地区"二选一大类里的地区那一支）。
        ///
        /// 置 true 只影响"是否允许/要求选地区"，**是否真的开选地区窗**仍由
        /// `StackEffectInstance.RequiresTarget`（`IsAreaTarget && Target.NeedsSelection`）决定 ⇒
        /// 声明了地区大类但 `NeedsSelection=false` 的效果（"所有地区"类）行为不变。
        /// </summary>
        private static bool WantsAreaTarget(Script.Data.Effects.EffectData data)
        {
            if (data == null) return false;
            if (data.NeedsAreaTarget) return true;
            var t = data.Target;
            if (t == null) return false;
            return t.Kind == TargetKind.Area || t.KindAlt == TargetKind.Area;
        }

        /// <summary>
        /// 【XQ 批次·2026-10-31】**事件卡门禁**（`EffectData.EventCardFilter/Relation/ExcludeSelf`）：
        /// 判断"引发本次事件的那张卡"是否满足本条效果的旁观条件。
        /// 空声明（三个字段都是缺省值）⇒ 直接放行，对既有卡**零影响**。
        /// 判定口径：
        ///  · `EventCardExcludeSelf` ⇒ 事件卡不能是本条效果的来源卡（卡文"**另一个**"）；
        ///  · `EventCardRelation` ⇒ `本方`＝同控制者、`敌方`＝不同控制者；其它取值 **fail-closed** 并报错
        ///    （防拼错静默放行全场）；
        ///  · `EventCardFilter` ⇒ 复用 `DeckSearchFilter`（`;`＝AND，`,`＝OR），未知字段 fail-closed。
        /// 只应在**收集阶段**调用——事件卡在结算时已不是同一个上下文（见 `EventCardFilter` 注释）。
        /// </summary>
        private bool MatchesEventCardGate(Script.Data.Effects.EffectData data, CardInstance self,
            CardInstance eventCard, TriggerContext ctx = null)
        {
            if (data == null) return true;
            if (ctx?.PlayedByEffectReveal == true && !data.ListenForEffectRevealAsPlay) return false;
            bool hasFilter = !string.IsNullOrWhiteSpace(data.EventCardFilter);
            bool hasRelation = !string.IsNullOrWhiteSpace(data.EventCardRelation);
            if (!hasFilter && !hasRelation && !data.EventCardMustBePublic && !data.EventCardExcludeSelf && !data.EventCardMustBeSelf
                && !data.EventCardNameMatchesRemembered && !data.EventCardIsAttachHost
                && !data.EventCardSameAreaAsSelf && !data.EventCardRequiresFieldCharacter
                && !data.EventCardMustBeCharacterOrCovert && !data.EventCardMustBeOwnCore && !data.EventAreaMustBeTask
                && string.IsNullOrWhiteSpace(data.EventCardHasCounter)) return true;

            if (eventCard == null)
            {
                GD.Print($"[Trigger] ⚠ {data.EffectId} 声明了事件卡门禁，但本事件没有事件卡 → 不收集");
                return false;
            }
            if (data.EventCardExcludeSelf && eventCard == self) return false;
            // 旁观进场与死亡按事件牌当时的身份筛选。监听者自己的朝向由 TriggerCovertMode
            // 另判（如 LC002）。死亡后进入墓地会翻正，不能再从当前牌面推断死亡时的身份。
            bool covertEvent = data.Timing switch
            {
                EffectTiming.EnterTriggerOther => eventCard.IsCovert,
                EffectTiming.OnCardDied => ctx?.DeathVersion is { } death && death.CardUid == eventCard.UID
                    ? death.WasCovert : eventCard.IsCovert,
                _ => false,
            };
            if (covertEvent)
            {
                if (data.EventCardRequiresFieldCharacter || data.EventCardMustBePublic
                    || data.EventCardNameMatchesRemembered) return false;
                // 只允许按公开朝向匹配。其余事件门禁（关系、标志、宿主等）仍逐项检查。
                if (hasFilter && data.EventCardFilter.Trim() is not
                    ("朝向:暗藏" or "朝向:暗藏者" or "状态:暗藏" or "状态:暗藏者")) return false;
                hasFilter = false;
            }
            if (data.EventCardMustBeOwnCore
                && EE?.ZoneManagerRef?.GetCoreCharacter(self?.EffectiveControllerId ?? -1) != eventCard) return false;
            if (data.EventAreaMustBeTask)
            {
                var area = EE?.TurnManagerRef?.AreaManagerRef?.GetAreaInstance(ctx?.TargetAreaId);
                if (area?.AreaTemplate == null || (area.AreaTemplate.Category & CardCategory.Quest) == 0) return false;
            }
            if (data.EventCardMustBeCharacterOrCovert)
            {
                bool isCharOrCovert = ctx?.HasLeaveSnapshot == true
                    ? (ctx.LeftWasCharacter || ctx.LeftWasCovert)
                    : ((ctx?.SourceZoneAtTrigger ?? eventCard.CurrentZone) == CardZone.AreaZone
                        && (eventCard.IsCovert || (eventCard.EffectiveCategoryFlag & CardCategory.Character) != 0));
                if (!isCharOrCovert)
                {
                    GD.Print($"[Trigger] {data.EffectId} 事件卡门禁未命中：{eventCard.PlayerTemplate?.CardName} " +
                             "离场前不是角色或暗藏者 → 不收集");
                    return false;
                }
            }
            if (data.EventCardRequiresFieldCharacter
                && ((ctx?.SourceZoneAtTrigger ?? eventCard.CurrentZone) != CardZone.AreaZone
                    || eventCard.IsCovert || eventCard.IsAttached
                    || (eventCard.EffectiveCategoryFlag & CardCategory.Character) == 0)) return false;
            // 【XQ 批E·2026-11-03】「死亡触发」＝**本卡自己**死亡：事件卡不是本条效果的来源卡 ⇒ 不收集。
            if (data.EventCardMustBeSelf && eventCard != self)
            {
                GD.Print($"[Trigger] {data.EffectId} 事件卡门禁未命中：事件卡是「{eventCard.PlayerTemplate?.CardName}」，" +
                         $"不是本卡自身 → 不收集（卡文『死亡触发』只认自己）");
                return false;
            }

            // 【LC 批B4·2026-11-07】「当**受此结附的角色**死亡时…」：事件卡须是本卡的**结附宿主**。
            // 同上，只在收集阶段判；死亡广播时结附关系尚未清除（`CardManager.ResolveDeath` 第 1 步）。
            // 【2026-11-28·成为目标】宿主判定的候选：新时机下事件卡＝`CauseCard`（打出的牌），
            // 而「受此结附的角色」指的是**事件主体**（`SourceCard`）。只在 CauseCard 非空时改取主体，
            // 其余时机（CauseCard 恒 null）逐字不变。
            var attachHostCandidate = ctx?.CauseCard != null ? (ctx.SourceCard ?? eventCard) : eventCard;
            if (data.EventCardIsAttachHost && !ReferenceEquals(self?.AttachedTo, attachHostCandidate))
            {
                GD.Print($"[Trigger] {data.EffectId} 事件卡门禁未命中：事件卡是「{attachHostCandidate?.PlayerTemplate?.CardName}」，" +
                         $"不是本卡的结附宿主「{self?.AttachedTo?.PlayerTemplate?.CardName ?? "（无）"}」→ 不收集");
                return false;
            }

            // 【LC 批B6·2026-11-08】「当…进入**本地区**时…」：事件卡须与本卡在同一地区。
            // 基准取**触发那一刻的快照**（`SourceAreaAtTrigger`＝进场进入的地区），不用实时 ZoneDetailId
            // —— 进场即死的卡在窗口打开时已在墓地、实时地区被清空。仅收集阶段判一次。
            if (data.EventCardSameAreaAsSelf)
            {
                string evtArea = !string.IsNullOrEmpty(ctx?.SourceAreaAtTrigger)
                    ? ctx.SourceAreaAtTrigger
                    : (eventCard.ZoneDetailId ?? "");
                // 【SYS-01 补项·2026-11-24】监听者的"本地区"取**离场前事实**：同批先离场的监听者
                // 此刻 `ZoneDetailId` 已被清空，用实时值会把"同地区"判成"不在本地区"而静默丢条。
                var selfFacts = ctx?.DeathBatchListeners?.For(self);
                string selfArea = selfFacts != null ? (selfFacts.AreaUid ?? "") : (self?.ZoneDetailId ?? "");
                if (string.IsNullOrEmpty(evtArea) || string.IsNullOrEmpty(selfArea)
                    || !string.Equals(evtArea, selfArea, System.StringComparison.Ordinal))
                {
                    GD.Print($"[Trigger] {data.EffectId} 事件卡门禁未命中：进场的是「{eventCard.PlayerTemplate?.CardName}」" +
                             $"（地区 {evtArea}），本卡所在地区 {selfArea} → 不在本地区，不收集");
                    return false;
                }
            }

            // 【NP67·2026-11-18】「当一个**其上有锁定标志的**敌方角色或暗藏者离场时…」（CQ018②）：
            // 事件卡身上须有指定标志。读取路径由 `HasCounterForGate` 统一收口
            // （死亡走快照、非死亡离场读实时值，理由见该方法注释）。
            // **只在收集阶段判**（同本方法其它门禁：事件卡是既成事实）。
            if (!string.IsNullOrWhiteSpace(data.EventCardHasCounter))
            {
                if (!HasCounterForGate(eventCard, data.EventCardHasCounter.Trim(), ctx))
                {
                    GD.Print($"[Trigger] {data.EffectId} 事件卡门禁未命中：{eventCard.PlayerTemplate?.CardName} " +
                             $"身上没有「{data.EventCardHasCounter}」→ 不收集");
                    return false;
                }
            }

            if (hasRelation)
            {
                int eventController =
                    data.Timing == EffectTiming.OnCardLeft && ctx?.HasLeaveSnapshot == true && ctx.LeftControllerId > 0
                        ? ctx.LeftControllerId
                    : (data.Timing is EffectTiming.OnCardDied or EffectTiming.OnFirstSecretDuelEnded
                        or EffectTiming.OnDeckCardsEnteredGraveyard)
                        && ctx?.TriggeringPlayerId > 0
                        ? ctx.TriggeringPlayerId
                        : eventCard.ControllerId;
                int listenerController = data.Timing == EffectTiming.OnCardDied
                    ? ctx?.DeathBatchListeners?.For(self)?.ControllerId ?? self.ControllerId
                    : self.ControllerId;
                bool ally = eventController == listenerController;
                switch (data.EventCardRelation.Trim())
                {
                    case "本方": if (!ally) return false; break;
                    case "敌方": if (ally) return false; break;
                    default:
                        GD.PrintErr($"[Trigger] ⚠ {data.EffectId} 的 EventCardRelation='{data.EventCardRelation}' " +
                                    "未登记（只支持 本方/敌方）→ fail-closed 不收集");
                        return false;
                }
            }

            if (data.EventCardMustBePublic && !eventCard.HasPublicKeyword) return false;

            // 进场触发可能先于持续授予登记。用当前对局检查前提，牌堆和打出事件沿用各自既有筛选。
            Func<string, bool> eventKeywordMatches = hasFilter && data.Timing == EffectTiming.EnterTriggerOther
                ? keyword => eventCard.IsExertingEffects && !eventCard.IsKeywordSuppressed(keyword)
                    && (eventCard.HasActiveKeyword(keyword) || (EffectEngine.Instance != null
                        && InherentKeywordRule.HasActiveInherentKeyword(eventCard, keyword, EffectEngine.Instance)))
                : null;
            if (hasFilter)
            {
                if (data.Timing == EffectTiming.OnDeckCardsEnteredGraveyard && ctx?.BatchCards != null)
                {
                    bool anyBatchMatch = false;
                    foreach (var bc in ctx.BatchCards)
                    {
                        if (bc != null && DeckSearchFilter.Matches(data.EventCardFilter, bc))
                        {
                            anyBatchMatch = true;
                            break;
                        }
                    }
                    if (!anyBatchMatch)
                    {
                        GD.Print($"[Trigger] {data.EffectId} 批次事件卡门禁未命中（共 {ctx.BatchCards.Count} 张，" +
                                 $"筛选='{data.EventCardFilter}'）→ 不收集");
                        return false;
                    }
                }
                else if (!DeckSearchFilter.Matches(data.EventCardFilter, eventCard,
                        keywordMatches: eventKeywordMatches, frozenSubCategories: FrozenEventCardSubCategories(data, ctx, eventCard)))
                {
                    GD.Print($"[Trigger] {data.EffectId} 事件卡门禁未命中：{eventCard.PlayerTemplate?.CardName} " +
                             $"(筛选='{data.EventCardFilter}') → 不收集");
                    return false;
                }
            }

            // 【XQ 批M·2026-11-04】「每当**该名称**的角色进场时」（XQ026 通缉令）：
            // 事件卡名必须等于**本卡记住的那个名字**（`CardInstance.NamedCardName`，由说出名称的效果写入）。
            // 这是**收集阶段**的门禁——写成 `Condition` 谓词会在结算时按目标卡重判（血教训，见 MEMORY）。
            // 没记住名字（空）⇒ fail-closed 不收集（"该名称"无从谈起）。
            if (data.EventCardNameMatchesRemembered)
            {
                string named = self?.NamedCardName;
                string evtName = eventCard.PlayerTemplate?.CardName ?? "";
                if (string.IsNullOrWhiteSpace(named))
                {
                    GD.Print($"[Trigger] {data.EffectId} 尚未说出卡名 → 不收集");
                    return false;
                }
                if (!string.Equals(named.Trim(), evtName.Trim(), System.StringComparison.Ordinal))
                {
                    GD.Print($"[Trigger] {data.EffectId} 事件卡名门禁未命中：进场的是「{evtName}」，" +
                             $"通缉的是「{named}」 → 不收集");
                    return false;
                }
            }
            return true;
        }

        /// <summary>死亡门禁只读该笔事件的类别。没有死亡事实的旧发点仍读实时值。</summary>
        private static System.Collections.Generic.IReadOnlyCollection<string> FrozenEventCardSubCategories(
            Script.Data.Effects.EffectData data, TriggerContext ctx, CardInstance eventCard)
            => data?.Timing == EffectTiming.OnCardDied && ctx?.DeathVersion?.CardUid == eventCard?.UID
                ? ctx?.DeathVersion?.SubCategories : null;

        /// <summary>
        /// 【2026-11-28·成为目标】**事件主体**门禁（`EventSubjectFilter` / `EventSubjectRelation`）。
        ///
        /// 与 <see cref="MatchesEventCardGate"/> 的分工：那个筛"事件卡"（`OnBecomeTarget` 下＝
        /// `ctx.CauseCard`，即**指定了目标的那张牌**）；本方法筛**被指定的那张卡**（`ctx.SourceCard`）。
        /// 卡文同时约束两者时（CQ007「本方吸血鬼或法师角色成为**敌方事务牌**的目标」）两边各写一段。
        ///
        /// 口径与事件卡门禁逐字对齐：
        ///  · 关系用 `ControllerId`（与 `EventCardRelation` 同款，夺控场景下两处不会分叉）；
        ///  · 筛选复用 `DeckSearchFilter`（`;`＝AND、`,`＝OR，未知字段 fail-closed）；
        ///  · 声明了却取不到主体 ⇒ fail-closed（不能"没主体就算通过"，那会放行全场）；
        ///  · 只在**收集阶段**判（事件是既成事实，写成 `Condition` 会在结算时按选定目标重判）。
        /// </summary>
        private static bool MatchesEventSubjectGate(Script.Data.Effects.EffectData data, CardInstance self,
            TriggerContext ctx)
        {
            if (data == null) return true;
            bool hasFilter = !string.IsNullOrWhiteSpace(data.EventSubjectFilter);
            bool hasRelation = !string.IsNullOrWhiteSpace(data.EventSubjectRelation);
            if (!hasFilter && !hasRelation) return true;

            var subject = ctx?.SourceCard ?? ctx?.ContextCard;
            if (subject == null)
            {
                GD.Print($"[Trigger] ⚠ {data.EffectId} 声明了事件主体门禁，但本事件没有事件主体 → 不收集");
                return false;
            }

            if (hasRelation)
            {
                bool ally = subject.ControllerId == self.ControllerId;
                switch (data.EventSubjectRelation.Trim())
                {
                    case "本方": if (!ally) return false; break;
                    case "敌方": if (ally) return false; break;
                    default:
                        GD.PrintErr($"[Trigger] ⚠ {data.EffectId} 的 EventSubjectRelation='{data.EventSubjectRelation}' " +
                                    "未登记（只支持 本方/敌方）→ fail-closed 不收集");
                        return false;
                }
            }

            if (hasFilter && !DeckSearchFilter.Matches(data.EventSubjectFilter, subject))
            {
                GD.Print($"[Trigger] {data.EffectId} 事件主体门禁未命中：{subject.PlayerTemplate?.CardName}" +
                         $"（筛选='{data.EventSubjectFilter}'）→ 不收集");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 【NP67·2026-11-18】`EventCardHasCounter` 的唯一判定入口。
        ///
        /// 两条读取路径按"事件卡此刻是否在死亡流程里"分流：
        ///  · `IsDying` ⇒ 死亡广播（在 `ResolveDeath` 里、离场之前）⇒ 用 `HadCounterAtDeath` 的**快照**。
        ///    为什么不能用实时值：死亡触发的结算晚于"进墓地"，进墓地会 `ResetToBaseState()` 清空计数器。
        ///  · 非死亡 ⇒ `OnCardLeft`（区域字段改写之前广播）⇒ 读**实时** `Counters`。
        ///    为什么不能一律用快照：`HadCounterAtDeath` 是"快照非空就只认快照"，
        ///    而复活后再次离场的卡身上快照是**上一次死亡**的残留，会误判成"仍有标志"。
        ///
        /// 标志名双向认「锁定标志／锁定标记」（引擎对同一概念存在两种写法，口径同
        /// `MassTargetPool.MeetsMinCounters` 与 `TargetRestriction.HasCounter`）。
        /// </summary>
        private static bool HasCounterForGate(CardInstance eventCard, string marker, TriggerContext ctx = null)
        {
            if (eventCard == null || string.IsNullOrWhiteSpace(marker)) return false;

            bool Check(string name)
            {
                if (ctx?.HasLeaveSnapshot == true)
                    return ctx.LeftCounters != null && ctx.LeftCounters.TryGetValue(name, out int ln) && ln > 0;
                return eventCard.IsDying
                    ? eventCard.HadCounterAtDeath(name)
                    : (eventCard.Counters != null && eventCard.Counters.TryGetValue(name, out int n) && n > 0);
            }

            if (Check(marker)) return true;
            if (marker == "锁定标志") return Check("锁定标记");
            if (marker == "锁定标记") return Check("锁定标志");
            return false;
        }

        /// <summary>
        /// 【P3·K13】把一个"关键词触发模板"克隆成**本条收集专用**的 `EffectData`（并带上可辨识的 EffectId）。
        /// 不能直接复用模板实例：模板是共享的（`KeywordEffects.RuntimeTriggerTemplates`），
        /// 而 EffectId 会参与 K23 次数登记与日志辨识，逐次克隆避免相互污染。
        /// 【判据㉖·纪律】**克隆必须带上该效果声明的每一道门禁**（来源状态 / 朝向 / 次数上限…）：
        /// 漏拷＝"模板声明了、运行期授予的那份却不过门禁"（本批实测：JC089 授予的【威名】
        /// 因 `RequireSourceUntapped` 未拷贝 ⇒ 宿主横置仍然触发）。
        /// </summary>
        private static Script.Data.Effects.EffectData CloneKeywordTemplate(Script.Data.Effects.EffectData src, string effectId)
            => new Script.Data.Effects.EffectData
            {
                EffectId = effectId,
                Timing = src.Timing,
                Forced = src.Forced,
                Condition = src.Condition,
                Target = src.Target,
                Actions = src.Actions,
                Duration = src.Duration,
                RequireSourceVersionUnchanged = src.RequireSourceVersionUnchanged,
                // —— 门禁（必须逐项拷贝，否则运行期授予的那份会绕过门禁）——
                RequireSourceUntapped = src.RequireSourceUntapped,
                TriggerCovertMode = src.TriggerCovertMode,
                MaxUsesPerTurn = src.MaxUsesPerTurn,
                CountTriggerUseOnPush = src.CountTriggerUseOnPush,
                MaxUsesPerGame = src.MaxUsesPerGame,
                FaqNote = src.FaqNote,
                // 【传闻·2026-11-09】这三项不拷会**静默失效**：
                //  · `Scope` 丢了 ⇒ 生效区回落成"附属/角色在场"，而传闻要判的是"已在墓地"
                //    （`IsEffectActiveInZone` 直接用声明值，缺省＝按卡类别默认区）⇒ 一条都收不到；
                //  · `EnterGraveyardFromZones` 丢了 ⇒ 来源区门禁消失，"任何形式进墓地"都触发（范围放大）；
                //  · `CardText` / `Hint` 丢了 ⇒ 排序窗与选目标窗没有卡文/提示（用户读作"效果没有文字"）。
                Scope = src.Scope,
                EnterGraveyardFromZones = src.EnterGraveyardFromZones,
                CollectOnInherentKeyword = src.CollectOnInherentKeyword,
                CardText = src.CardText,
                Hint = src.Hint,
            };

        /// <summary>
        /// 以**指定的来源地区**跑一次"有没有合法目标"门禁。
        ///
        /// 为什么要包一层：注入的 `HasLegalTargetsForTrigger` 只拿得到 `TriggerContext`，而候选枚举
        /// （`TurnManager.HasLegalTargetsForTrigger` → `GetValidTargetUidsForTrigger`）读的是
        /// `ctx.SourceAreaAtTrigger`。旁听者的来源地区是**它自己所在地区**，不是事件地区（见
        /// `SourceAreaForSnapshot`）；直接把事件上下文递进去，会让"本地区目标"类触发按**事件地**判候选
        /// —— 与收集后真正入栈的地区不一致（"窗口里有、结算时选不到"或反之）。
        ///
        /// 只在本调用内临时替换、`finally` 原样还原：`TriggerContext` 是本次发点的局部对象，
        /// 但同一上下文会被多条效果复用，不能留下被改过的值（事件地区仍供谓词使用）。
        /// </summary>
        private bool HasLegalTargetsFor(CardInstance card, EffectData data, TriggerContext ctx, string sourceAreaAtTrigger)
        {
            if (HasLegalTargetsForTrigger == null) return true;
            if (ctx == null) return HasLegalTargetsForTrigger(card, data, null);
            string saved = ctx.SourceAreaAtTrigger;
            ctx.SourceAreaAtTrigger = sourceAreaAtTrigger;
            try { return HasLegalTargetsForTrigger(card, data, ctx); }
            finally { ctx.SourceAreaAtTrigger = saved; }
        }

        /// <summary>
        /// 统一收集卡面固有或获得的传闻。
        ///
        /// 只处理模板 `CollectOnInherentKeyword = true` 的关键词（目前只有「传闻」）：
        /// 卡面写了该关键词 ⇒ 这条触发成立，**不需要**卡脚本再写一条同名 `EffectData`。
        /// 运行期授予通道会跳过传闻，避免重复合成。
        ///
        /// 逐层门禁（缺一层都是静默跑错）：
        ///  ① 自身语义——只有"这张卡自己"是事件主体才收（否则场上任意一张传闻卡都会被别人的进墓地触发）；
        ///  ② 生效区——按模板声明的 `Scope`（传闻＝墓地）；
        ///  ③ 来源区——`EnterGraveyardFromZones`（传闻＝手牌/牌库），读 `TriggerContext.PreviousZone`；
        ///  ④ 无合法目标 ⇒ 不收集（同 `HasLegalTargetsForTrigger` 的既有口径，避免"进窗后选不了目标"）。
        /// </summary>
        private void CollectInherentKeywordTriggers(GameEvent evt, EffectTiming timing, TriggerContext ctx, CardInstance card,
            CardZone? zoneAtTrigger, bool isEventSubject, List<StackEffectInstance> collected)
        {
            if (card == null || ctx == null) return;
            var tmpl = card.PlayerTemplate;
            if (tmpl == null) return;
            if (!isEventSubject || !ReferenceEquals(card, ctx.SourceCard)) return;

            foreach (var kv in Script.Data.Effects.KeywordEffects.RuntimeTriggerTemplates())
            {
                var template = kv.Value;
                if (template == null || !template.CollectOnInherentKeyword) continue;
                if (template.Timing != timing) continue;
                // 【2026-11-10 用户裁定为 BUG】前提门禁**不再只认「传闻」**：
                // 所有卡面固有的触发类关键词统一走 `InherentKeywordRule`（尊重 `PrereqSpec`）。
                // 旧写法先用模板级 `HasInherentKeyword` 判"有没有这个词"，再单独给传闻补一道前提 ——
                // 其余【隐秘】/【暴露】前缀的关键词一旦进入本通道，就会在标志不足时被当成恒有（静默多触发）。
                bool isFamous = string.Equals(kv.Key, FamousKeywordRule.Keyword, System.StringComparison.Ordinal);
                if (isFamous && EE?.IsFamousAbilityBlocked(card.EffectiveControllerId) == true) continue;
                if (!InherentKeywordRule.HasActiveInherentKeyword(card, kv.Key, EE))
                {
                    // 【WM095·2026-11-30】"所有**你拥有**的梦境、梦魇和幽灵牌获得【传闻】"是**跨卡授予**：
                    // 模板里没有这个词、卡自己的运行期账本也不会多出一条 ⇒ 上面那条门禁必然拦下。
                    // 授予同样让这张牌"此刻真的具有传闻"⇒ 走同一条收集通道（判定统一走 `HasEffectiveFamous`）。
                    bool granted = isFamous && FamousKeywordRule.HasEffectiveFamous(card);
                    if (!granted)
                    {
                        GD.Print($"[Trigger] ⏭ {tmpl.CardName} 跳过【{kv.Key}】：卡面未固有该词，或其持续前提此刻不成立");
                        continue;
                    }
                    GD.Print($"[Trigger] 📻 {tmpl.CardName} 的【{kv.Key}】来自跨卡授予（WM095 午夜电台）⇒ 照常收集");
                }
                if (EE == null || !EffectEngine.IsEffectActiveInZone(template, card, zoneAtTrigger))
                {
                    GD.Print($"[Trigger] ⚠ {tmpl.CardName} 跳过【{kv.Key}】：生效区不匹配"
                           + $"（声明 Scope={template.Scope}，触发时区={(zoneAtTrigger?.ToString() ?? "—")}）");
                    continue;
                }
                if (!MatchesEnterGraveyardFromZones(template, ctx))
                {
                    GD.Print($"[Trigger] ⏭ {tmpl.CardName} 跳过【{kv.Key}】：不是从「{template.EnterGraveyardFromZones}」进的墓地"
                           + $"（实际来源区＝{(ctx.PreviousZone?.ToString() ?? "未知")}）");
                    continue;
                }
                // 传闻收效果送墓及卡牌弃牌代价。恢复步骤手牌上限与 PM 普通搬运都排除。
                if (isFamous && !FamousKeywordRule.MatchesGraveyardEntryCause(ctx))
                {
                    GD.Print($"[Trigger] ⏭ {tmpl.CardName} 跳过【传闻】：入墓致因不属于牌效或弃牌代价"
                           + $"（路径={ctx?.GraveyardCause}，效果造成={ctx?.GraveyardByEffect}）");
                    continue;
                }
                if (!HasLegalTargetsFor(card, template, ctx, ctx?.SourceAreaAtTrigger))
                {
                    GD.Print($"[Trigger] ⏭ {tmpl.CardName} 的【{kv.Key}】不收集：当前没有合法目标");
                    continue;
                }
                var synth = CloneKeywordTemplate(template, $"Keyword_{kv.Key}");
                collected.Add(new StackEffectInstance
                {
                    UID = StackEffectInstance.NewTriggerUid(),
                    Source = card,
                    OwnerPlayerId = card.EffectiveControllerId,
                    ControllerId = card.EffectiveControllerId,
                    EffectDataRef = synth,
                    TargetCardUid = ctx.ContextCard?.UID ?? "",
                    GateEventCardUid = ctx.EffectiveContextCard?.UID,
                    GateSourceZone = zoneAtTrigger.HasValue && !EffectEngine.IsEffectActiveInZone(template, card)
                        ? zoneAtTrigger : card.CurrentZone,
                    GateSourceVersion = card.VersionId,
                    GateEvent = evt.ToString(),
                    HasValidTarget = true,
                    IsAreaTarget = false,
                    EventAmount = ctx.ExtraInt,
                    WinnerId = ctx.TriggeringPlayerId,
                    TargetAreaId = ctx.TargetAreaId,
                    SourceAreaAtTrigger = ctx.SourceAreaAtTrigger,
                });
                GD.Print($"[Trigger] 【关键词触发·卡面固有】{tmpl.CardName}：按 `{timing}` 收集【{kv.Key}】"
                       + $"（来源区＝{ctx.PreviousZone}）");
            }
        }

        /// <summary>
        /// 匹配声明的 `EffectData.EnterGraveyardFromZones`（空清单＝不限）。
        /// 普通入墓触发和传闻复用 `FamousKeywordRule.MatchesEnterGraveyardFromZones`。
        /// **不要**用 `SourceZoneAtTrigger` 代替 `PreviousZone`：那个是"触发那一刻"，进墓地触发时恒为墓地
        /// ⇒ 判定永远成立（等于没有门禁）。
        /// </summary>
        private static bool MatchesEnterGraveyardFromZones(Script.Data.Effects.EffectData template, TriggerContext ctx)
            => FamousKeywordRule.MatchesEnterGraveyardFromZones(template, ctx);

        private static bool MatchesGraveyardTrigger(GraveyardTriggerMatch match, TriggerContext ctx, int listener)
            => match switch
            {
                GraveyardTriggerMatch.Any => true,
                GraveyardTriggerMatch.OwnResolvedHandSorcery =>
                    ctx.GraveyardOriginPlayerId == listener && ctx.PreviousZone == CardZone.Stack
                    && ctx.GraveyardCause == GraveyardEntryCause.ResolvedHandSorcery,
                GraveyardTriggerMatch.EnemyFamousDiscardOrDeckEntry =>
                    ctx.GraveyardOriginPlayerId is 1 or 2 && ctx.GraveyardOriginPlayerId != listener
                    && ctx.WasFamousBeforeGraveyardEntry && (ctx.PreviousZone == CardZone.Deck
                        || (ctx.PreviousZone == CardZone.Hand
                            && ctx.GraveyardCause is GraveyardEntryCause.Discard or GraveyardEntryCause.DiscardCost)),
                _ => false,
            };

        /// <summary>
        /// 【2026-11-17】该条件谓词读的是**事件当事人**（对抗胜者／引发玩家），而不是"来源卡控制者"吗？
        ///
        /// 背景：「隐秘：」段收集时，参与者分支把"判定用的玩家"强制成来源卡控制者——因为卡文里
        /// 「若**你的**资产区具有【黄】」的主体确实是控制者。但同一段也可能写「若**你赢得本次**
        /// 隐秘对抗」，那是事件当事人语义。两者被压成同一个值之后，`WinnerIsSelf` 退化成
        /// `控制者 == 控制者` **恒真**（实测：WM069-1 在本方落败时仍被收集）。
        ///
        /// 故这类谓词**跳过控制者覆盖**，直接用 `ctx.TriggeringPlayerId`（`SecretDuelWon` 广播时＝胜者）。
        /// 支持 `A&amp;B` 组合写法（段内 `谓词|参数`），任一段命中即整体按事件语义。
        /// ⚠ 将来新增"当事人"类谓词必须加进本表，否则它在隐秘段会静默恒真（多触发、不报错）。
        /// </summary>
        private static bool UsesEventPlayerSemantics(string predicate)
        {
            if (string.IsNullOrEmpty(predicate)) return false;
            foreach (var rawSeg in predicate.Split('&'))
            {
                switch (rawSeg.Split('|')[0].Trim())
                {
                    case "WinnerIsSelf":
                    case "SecretDuelWinnerIsSelf":
                    case "WinnerInSameArea":
                    case "TriggerBySelf":
                    case "TriggerByEnemy":
                    case "WonSecretDuelThisTurn":
                    case "本回合曾赢得隐秘对抗":
                        return true;
                }
            }
            return false;
        }


        private Dictionary<Script.Data.Cards.PlayerCardData, (int First, int Count)> _idleMatches;

        /// <summary>
        /// 总线入口：由 GameEventBus.Dispatch 在每次事件广播时调用。统一负责"事件→时机→收集触发"的匹配。
        /// 处理流程：
        ///  1. 若未注入 GetAllInstances/RunTriggerPhase（测试/未初始化）则跳过；
        ///  2. 查 EventToTiming 字典：找不到映射的事件直接跳过（保证"未登记即不触发"，不会误伤）；
        ///  3. 遍历场上 AreaZone 卡，按 ctx.EffectiveContextCard 做条件判定，命中即生成 StackEffectInstance；
        ///  4. 反应/机动类时机走 RunTriggerPhase 排序窗口；进场/现身类在 DirectPushEvents 中直接入栈。
        /// 注意：本方法只"收集并派发触发"，不负责 Emit 事件本身；事件的 Emit 由各业务点（见 EffectTiming 注释【待接】）完成。
        /// </summary>
        public void HandleEvent(GameEvent evt, TriggerContext ctx)
        {
            if (GetAllInstances == null || RunTriggerPhase == null)
            {
                GD.Print($"[TriggerRegistry] ⚠ 未注入 GetAllInstances/RunTriggerPhase，事件 {evt} 跳过");
                return;
            }
            if (!EventToTiming.TryGetValue(evt, out var timing))
            {
                GD.Print($"[TriggerRegistry] ⚠ 事件 {evt} 暂无 EffectTiming 映射，跳过");
                return;
            }
            ctx ??= new TriggerContext();

            var collected = new List<StackEffectInstance>();
            int scanned = 0, skippedZone = 0, skippedCond = 0;
            bool isManeuver = (timing == EffectTiming.ManeuverTrigger);
            // 条件判定用的"被检查对象"：ContextCard 缺省时回落到 SourceCard
            // （如 EnterTrigger 无结附目标时，仍应让谓词拿到刚进场的那张卡）
            var conditionCard = ctx.EffectiveContextCard;

#if !GODOT_WEB
            GD.Print($"[Trigger] 事件 {evt} 上下文: {ctx}");
#endif

            // 【隐秘对抗·2026-11-10 用户口径】「隐秘：」段（「在本次隐秘对抗后…」）的扫描集合
            // **只取本次的展示牌**，不走常规场上扫描：
            //  · 展示牌已按规则回**牌库底**（`SecretDuelReturnShownToBottom`）⇒ `GetAllInstances()` 扫不到；
            //  · 反过来"扫全场"会让任何一次隐秘对抗结束都触发场上所有同名卡（静默多触发）。
            // 缺展示名单也不回退到场上扫描，场上获胜触发另走 OnSecretDuelWon。
            bool keepDuelCards = evt == GameEvent.OnSecretDuelEndingBeforeShownReturn;
            bool isSecretDuelEnded = evt == GameEvent.OnSecretDuelEnded;
            if (isSecretDuelEnded && EE?.IsSecretBoxBlanked() == true) return;
            var scanSource = isSecretDuelEnded
                ? (System.Collections.Generic.IEnumerable<CardInstance>)ctx.SecretDuelShown ?? System.Linq.Enumerable.Empty<CardInstance>()
                : GetAllInstances();

            // Collecting listeners only reads the board. Share declaration scans here,
            // never across pending-effect consumption, dispatch or the next event.
            bool MatchesEvent(EffectData data)
            {
                bool observesArrivalByMove = evt == GameEvent.OnMove
                    && data.Timing is (EffectTiming.EnterTrigger or EffectTiming.EnterTriggerOther)
                    && data.ObserveCrossAreaMove
                    && ctx.PreviousZone == CardZone.AreaZone && ctx.SourceCard?.IsCovert == false
                    && !string.IsNullOrEmpty(ctx.ExtraString) && ctx.ExtraString != ctx.SourceAreaAtTrigger;
                return data.Timing == timing || observesArrivalByMove
                    || (evt == GameEvent.EnterTrigger && data.Timing == EffectTiming.EnterTriggerOther)
                    || (evt == GameEvent.UncoverTrigger && data.Timing == EffectTiming.UncoverTriggerOther)
                    || (evt == GameEvent.OnSealed && data.Timing == EffectTiming.OnSealedOther)
                    || (evt == GameEvent.OnMove && data.Timing == EffectTiming.OnMoveOther);
            }

            // 只在本次事件内共用印刷时点。死亡批次授予、关键词与来源版本仍逐实例判定。
            // 同步嵌套事件独立租用；仅复用容器，不保留模板或匹配结果。
            var areaMatches = evt == GameEvent.OnCardLeft ? EE?.ZoneManagerRef?.AreaLeaveMatches : null;
            var firstMatches = areaMatches ?? _idleMatches ?? new Dictionary<Script.Data.Cards.PlayerCardData, (int First, int Count)>(
                48, ReferenceEqualityComparer.Instance);
            if (areaMatches == null) _idleMatches = null;
            List<KeyValuePair<string, EffectData>> keywords = null;
            foreach (var pair in KeywordEffects.RuntimeTriggerTemplates())
                if (pair.Value?.Timing == timing) (keywords ??= new()).Add(pair);

            using (EE?.BeginLegalityProjection())
            foreach (var card in scanSource)
            {
                if (card == null) continue;
                var tmpl = card.PlayerTemplate;
                if (tmpl == null) continue;
                // 「隐秘：」段的门禁＝**本卡就是本次对抗的展示牌**（参与者身份即生效条件）。
                // 它此刻在牌库底是**规则的正常结果**，不是"离场"，故其效果**不走**生效区判定
                // （角色卡默认生效区＝争夺区，牌库永远不匹配 ⇒ 若照常判，这条通道永远收不到）。
                bool isDuelParticipant = isSecretDuelEnded && ctx.IsSecretDuelParticipant(card);

                // 规则1：触发源区判定——交由内层 foreach 对每个效果用 IsEffectActiveInZone 做效果粒度判定
                // （方案C：附属卡默认仅 AttachedZone；角色卡仅 AreaZone；显式声明 Scope 的效果按声明）。
                // 【方案C 后续改动方向】旧整卡判定（isAttachZone/allowAttach/isAttachment + 整卡 return）
                // 已收敛为下方 foreach 内的 IsEffectActiveInZone(data, card) 效果粒度判定；
                // 进场/现身例外（规则1.6）仍在 foreach 内单独保留（仅触发来源卡自身），勿在此重复写区判断。

                var printed = tmpl.EffectDataList;
                var grants = timing == EffectTiming.OnCardDied && ReferenceEquals(card, ctx.SourceCard)
                    ? ctx.DeathBatchListeners?.For(card)?.GrantedDeathTriggers ?? EE?.GetGrantedDeathTriggers(card)
                    : null;
                // 【触发语义·场景校正】触发只判"条件是否满足过"，不看来源此刻身在何处：
                // 当扫描到的正是"事件主体卡"（或事件本身无主体卡，如赢取地区）时，用上下文带来的
                // **触发时区域**替代实时 CurrentZone 做生效区判定。覆盖两类必须成立的场景：
                //   · 死亡触发：卡进入墓地之后才有窗口 → 角色卡（默认生效区=争夺区）不会被误杀；
                //   · 进场即死：进场触发窗口打开时卡已在墓地 → 同样照常收集。
                // 旁观者（反应类，如 XG001 看别人打出事务）不是事件主体，仍按实时区域判定。
                if (!firstMatches.TryGetValue(tmpl, out var range))
                {
                    int count = printed?.Count ?? 0;
                    int first = 0;
                    while (first < count && !(printed[first] is { } effect && MatchesEvent(effect))) first++;
                    firstMatches.Add(tmpl, range = (first, count));
                }
                int printedCount = range.Count;
                int effectCount = printedCount + (grants?.Count ?? 0);
                if (range.First == effectCount && keywords == null &&
                    !(timing == EffectTiming.UncoverTrigger && card == ctx.SourceCard && card.GrantedStrikeAmounts.Count > 0))
                    continue;
                // 整卡限制也覆盖印刷列表之外的授予、固有关键词和袭击。
                if (EE?.IsTextBlank(card) == true || (card.CurrentZone.IsGraveyardLike() &&
                    evt != GameEvent.OnCardDied && EE?.IsGraveyardLocked(card) == true)) continue;
                bool discardedSelf = evt == GameEvent.OnDiscard && ctx.DiscardedCards?.Contains(card) == true;
                bool isEventSubject = ctx.SourceCard == null || card == ctx.SourceCard || discardedSelf;
                // 【SYS-01 补项·2026-11-24】同批同时死亡：**非事件主体**（＝监听者）按批次开始那一刻的
                // 离场前事实判监听资格。已经在本批里先离场的监听者（此刻在墓地）凭快照仍算"在争夺区"，
                // 收集结果因此与冲刷顺序无关；事件主体自身仍用发点带来的"死亡时区域"。
                var batchFacts = isEventSubject ? null : ctx.DeathBatchListeners?.For(card);
                CardZone? zoneAtTrigger = isEventSubject ? ctx.SourceZoneAtTrigger : batchFacts?.Zone;
                // 【SYS-01 补项】监听者的控制者也取离场前事实：进墓地会把 ControllerId 重置成拥有者
                // （`TransferOwnership`），先离场的监听者若用实时值，触发归属会从"控制者"漂成"拥有者"。
                int listenerControllerId = isEventSubject
                    ? card.EffectiveControllerId
                    : (batchFacts?.ControllerId ?? card.EffectiveControllerId);
                if (CannotObserveHeadquarters(timing, ctx, listenerControllerId)) continue;
                // 【JZ016·2026-11-28】**来源地区 ≠ 事件地区**，两者必须分开取：
                //  · 事件主体：上下文带来的历史事实（死亡地/进场地）优先 —— 此刻卡可能已在墓地；
                //  · 旁听者：**当时自己所在的地区**（同批死亡取离场前快照），绝不能读事件地区
                //    —— 否则"旁观者与事件主体不在同一区"时，「本地区」会错读成事件地（用户报障）；
                //  · 无主体广播：上下文不带事件地区，逐卡取自身当时落点。
                // 事件地区照旧由 `ctx.TargetAreaId` / `ctx.SourceAreaAtTrigger` 供**触发谓词**使用；
                // 这里只决定写进栈条目的"来源地区"快照（供「本地区」落点/候选与结算复检）。
                string SourceAreaForSnapshot()
                {
                    if (isEventSubject && ctx.SourceCard != null && !string.IsNullOrEmpty(ctx.SourceAreaAtTrigger))
                        return ctx.SourceAreaAtTrigger;
                    if (batchFacts != null)
                        return string.IsNullOrEmpty(batchFacts.AreaUid) ? null : batchFacts.AreaUid;
                    return card.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone ? card.ZoneDetailId : null;
                }
                // 「隐秘：」段的"你"＝**本卡的控制者**（如卡文「若你的资产区具有【黄】」的条件主体），
                // 不是对抗胜者（`OnSecretDuelEnded` 含平手，胜者可能是 -1）。其余时机逐字沿用上下文。
                // ⚠ 例外见 `UsesEventPlayerSemantics`：胜负/引发者语义的谓词必须拿**事件当事人**，
                //    否则参与者分支会让它们恒真（2026-11-17 实测：WM069-1「若你赢得本次隐秘对抗」
                //    在本方落败时仍被收集 = 该谓词被控制者值架空）。故下面按效果逐一取判定玩家。
                // Printed effects precede granted death triggers. Only grants are version-bound.
                for (int effectIndex = range.First; effectIndex < effectCount; effectIndex++)
                {
                    bool granted = effectIndex >= printedCount;
                    var data = granted ? grants[effectIndex - printedCount] : printed[effectIndex];
                    if (data == null || (granted && data.GrantedTriggerSourceVersion >= 0 &&
                        data.GrantedTriggerSourceVersion != card.VersionId)) continue;
                    if ((keepDuelCards || isSecretDuelEnded) && data.KeepOwnDuelShownUntilTrigger != keepDuelCards) continue;
                    if (keepDuelCards && (ctx.DuelShownReturn == null || listenerControllerId is not (1 or 2)
                        || ctx.DuelShownReturn.UnmovedShown(listenerControllerId) == null)) continue;
                    // 【XQ 批·2026-10-31】**旁观进场**（`EnterTriggerOther`）与自身进场共用同一个总线事件
                    // `GameEvent.EnterTrigger`（触点不变）——故这里显式放行，其余时机仍要求精确相等。
                    // 【JZ 批E·2026-11-11】同款：**旁观现身**（`UncoverTriggerOther`）与自身现身共用
                    // `GameEvent.UncoverTrigger`——广播侧一个字节都不动（`RevealCard` 早就带着
                    // `ctx.SourceCard`＝现身的那张卡在发，任何卡都收得到），缺的只是下面这条收集侧放行。
                    if (!MatchesEvent(data)) continue;
                    // 【2026-11·JC061】`OnMove` 变体只处理"从**另一个地区**移动而来"（机动/夺控）。
                    // "非场地区 → 争夺区"的进场会**同时**发 EnterTrigger 与 OnMove（见 `ZoneManager.MoveToArea`），
                    // 进场已由同卡的 `EnterTrigger` 变体负责 ⇒ 这里跳过，避免"打出一次触发两次"。
                    // 判据＝`TriggerContext.ExtraString`（OnMove 里存**来源地区 UID**；进场型移动为空）。
                    if (evt == GameEvent.OnSealed && data.SealedCardMustBeSpirit && !ctx.WasSpiritBeforeSeal) continue;
                    if (data.EnterGraveyardByHostFlickerOnly && !ctx.EnteredGraveyardByHostFlicker) continue;
                    if (evt == GameEvent.OnEnterGraveyard
                        && (!MatchesGraveyardTrigger(data.GraveyardMatch, ctx, listenerControllerId)
                            || !MatchesEnterGraveyardFromZones(data, ctx))) continue;
                    if (FamousKeywordRule.IsFamousAbility(data) && (!ReferenceEquals(card, ctx.SourceCard)
                        || !FamousKeywordRule.MatchesGraveyardEntryCause(ctx)
                        || EE?.EvaluatePrereq(card, data) != true
                        || EE?.IsFamousAbilityBlocked(listenerControllerId) == true)) continue;
                    // 【WM006④·2026-11-17】「**非抓牌步骤**抓牌」（`OnDraw` 专用）：判据是广播那一刻的
                    // 阶段快照 `ctx.IsDrawStepDraw`，不是收集期的 `CurrentPhase`（抓牌步骤内的效果抓牌、
                    // 响应窗口续算回读都会得到错误阶段）。
                    if (data.NotInDrawStepOnly && ctx.IsDrawStepDraw)
                    {
                        GD.Print($"[Trigger] ⏭ {tmpl.CardName} 跳过 {data.EffectId}：本次抓牌发生在抓牌步骤（卡文要求「非抓牌步骤」）");
                        continue;
                    }
                    if (data.OnMoveFromAreaOnly && timing == EffectTiming.OnMove
                        && (string.IsNullOrEmpty(ctx.ExtraString)
                            || (ctx.PreviousZone.HasValue && ctx.PreviousZone.Value != CardZone.AreaZone)
                            || string.Equals(ctx.ExtraString, ctx.SourceAreaAtTrigger, System.StringComparison.Ordinal)))
                    {
                        GD.Print($"[Trigger] ⏭ {tmpl.CardName} 跳过 {data.EffectId}：OnMove 变体只处理地区间移动（进场交给 EnterTrigger 变体）");
                        continue;
                    }
                    // 【XQ 批2·2026-10-31】"本地区所有角色不能发动触发能力"（XQ001 联会禁音使）：
                    // 被封锁的卡**根本不入堆叠**——"发动不了"不等于"发动了没效果"，
                    // 后者会白占一个优先权窗口（对手还得让过），规则上不该发生。
                    if (EE?.IsAbilityLocked(card, "触发") == true)
                    {
                        // 【2026-11-08·可观测性】此分支此前**完全静默**（只 continue、不打印、不计数），
                        // 是"卡明明在场上、触发却一条都不产生"最难查的一种：日志上只剩 `扫描=0`。
                        // 用户报「XQ016 进场触发不触发」，实测就是被同地区未横置的 XQ001 联会禁音使封了
                        // （卡文"所有本地区的角色"，**含己方**），行为正确但日志无从判断。
                        // 现打印封锁来源，一行定位"谁封的、封在哪个地区、封的哪类能力"。
                        var locker = EE.FindAbilityLockSource(card, "触发");
                        GD.Print($"[Trigger] ⛔ {tmpl.CardName} 跳过效果 {data.EffectId}："
                               + $"本地区「触发」能力被『{locker?.PlayerTemplate?.CardName ?? "?"}』封锁"
                               + $"（地区 {card.ZoneDetailId}，XQ001 类持续效果）→ 不收集");
                        continue;
                    }
                    // 【JC124·构筑级全局触发】带该声明的效果**不走**"扫描场上实例"的常规收集：
                    // 它由 `DeckLevelTriggerRule` 按"已登记玩家"合成（来源＝卡组里的那张实例）。
                    // 若在此同时收集，那张牌在场时会**重复收集**（同一死亡角色被回场两次）。
                    if (data.DeckLevelRegistration) continue;
                    // 方案C：触发效果生效区判定（效果粒度）。默认：附属=AttachedZone，角色=AreaZone；
                    // 显式声明 Scope 的效果按声明（如未来墓地/手牌触发）。不在此区则跳过该效果。
                    // 【隐秘对抗·2026-11-10】「隐秘：」段的参与者**豁免**本判定：它的生效条件就是
                    // "本卡被用于本次对抗"，而回底后所在区（Deck）本就不是角色卡的生效区。
                    var effectZoneAtTrigger = evt == GameEvent.OnSealed && isEventSubject && data.ObserveSelfSealOnField
                        ? ctx.PreviousZone ?? zoneAtTrigger
                        : zoneAtTrigger;
                    if (!isDuelParticipant && (EE == null || !EffectEngine.IsEffectActiveInZone(data, card, effectZoneAtTrigger)))
                    {
                        skippedZone++;
                        // 【2026-10-30·可观测性】该效果**时机已命中**却因生效区判定被丢掉——这是"卡明明在场上
                        // 却完全不触发"的最常见静默失败（此前只有计数器、没有行日志，只能靠猜）。
                        // 显式打印 scope 与实时区，一眼能看出"附属在争夺区 / 角色在附属区 / 声明写错"。
#if !GODOT_WEB
                        if (EE != null)
                            GD.Print($"[Trigger] ⚠ {tmpl.CardName} 跳过效果 {data.EffectId}：生效区不匹配"
                                   + $"（声明 Scope={data.Scope}，卡当前区={card.CurrentZone}，触发时区={(effectZoneAtTrigger?.ToString() ?? "—")}）");
#endif
                        continue;
                    }

                    // 规则1.6（D40）：进场触发(EnterTrigger)/现身触发(UncoverTrigger) 属"自身进场/现身"语义，
                    // 仅当触发源卡 == 事件来源卡时才收集——避免任意卡进场/现身误触发他人身上的进场/现身类效果
                    // （如：公路骑士现身误触发巨石阵看护人的 JC002）。反应类时机（OnCardPlayed/PlayedSorcery 等）
                    // 不在此限，仍对所有场上卡全局扫描。
                    // 【P3】"被潜伏/翻面时"(OnLatent) 同属**自身**语义（只有被潜伏的那张卡自己的效果成立）。
                    // 【P0·修复】"进入/移动到某个地区"(OnMove) 也同属**自身**语义：卡文都是
                    // 「当**此卡**进入一个地区时」（JC061/JC087），而 `OnMove` 是"任何卡位置变更都广播"的事件
                    // ⇒ 若不在此限，别人的角色移动/进场会误触发本卡的效果（实测：对手暗藏者进场即触发 JC061）。
                    // 若将来出现"当**其他**角色进入本地区时"这类**旁观**效果，需另加时机或谓词（不在此放开）。
                    // 【2026-10-31 修复·JC100/JC110】**"被封印时"(OnSealed) 同属自身语义**：
                    // 卡文是「当**此卡**被封印在一个角色上时」，而 `OnSealed` 是"任何一张卡被封印都广播"。
                    // 若不在此限：封印区里**已经封好**的同名/同控制者卡会在**别人被封印**时被重新收集一次
                    // ⇒ 玩家实测"只有 2 张 JC110 被封印，却触发了 4 次 JC110 的被封印效果"（n 张会累加成 n(n+1)/2 次）。
                    // 判据与上面四个时机完全一致（`card != ctx.SourceCard` ⇒ 跳过），不引第二套规则。
                    // 【XQ 批·2026-10-31】**判据从"事件"改成"该效果声明的时机"**：`EnterTriggerOther`
                    // （旁观进场）与 `EnterTrigger` 共用同一个 `GameEvent.EnterTrigger`，若仍按事件判，
                    // 旁观效果会被这条自身语义规则一并丢掉（永远收不到）。五个事件与其时机一一对应
                    // （见上方 `EventToTiming`），故对既有五类效果**行为完全不变**。
                    // 【LC 批B5】受伤/受创伤同属**自身**语义：「当**此卡**受到伤害/创伤时」，
                    // 事件是"任意卡受伤都广播"，不加上会把全场同名卡的效果全部收集进来。
                    bool selfOnlyTiming = data.Timing is EffectTiming.EnterTrigger or EffectTiming.UncoverTrigger
                        or EffectTiming.OnLatent or EffectTiming.OnMove or EffectTiming.OnSealed
                        or EffectTiming.OnDamaged or EffectTiming.OnTrauma
                        or EffectTiming.OnInspected or EffectTiming.OnDestroyed;
                    // 【JZ 批C·2026-11-10·JZ041】例外：声明了 `EventCardIsAttachHost`（"当**受此结附的角色**…"）的
                    // **附属**必须能收到"宿主身上的事件"。上面的自身语义门禁按 `card == ctx.SourceCard` 判，
                    // 而受伤事件的 `SourceCard` 是**受伤的角色**、不是结附在它身上的附属 ⇒ 衰败之环永远收不到，
                    // 表现为"宿主受伤了却什么都没发生"（实测）。放行的范围由下面的
                    // `MatchesEventCardGate` 精确收紧（`self.AttachedTo == 事件卡`），不会把全场同名卡都收进来。
                    // ⚠ 只有显式声明该字段的效果才走例外；缺省 `false` ⇒ 既有五类时机的行为逐字不变。
                    // 【WM 批P·2026-11-19】同款例外的第二种：`SealedHostIsSelf`（「每当有卡牌被封印在**本卡**上时」）。
                    // `OnSealed` 的 `SourceCard` 是**被封印的那张牌**、不是宿主，自身语义门禁会把它整个丢掉；
                    // 放行范围由下面的 `SealedHostIsSelf && ctx.SealedHost != card` 精确收紧。
                    if (selfOnlyTiming && !data.EventCardIsAttachHost && !data.SealedHostIsSelf && card != ctx.SourceCard)
                    {
                        continue;
                    }

                    // 【XQ 批次·2026-10-31】**事件卡门禁**：卡文「当**另一个**本方<子类别>角色进场时…」
                    // 这类**旁观**效果要按"引发事件的那张卡"来筛（阵营／类别／是不是另一个）。
                    // ⚠ **只在这里判一次**：事件是既成事实，写进 `Condition` 会在**结算时重判**
                    // （那时 `TriggerContextCard` 已换成玩家选定的目标）⇒ 收集时 true、结算时 false，
                    // 整条效果被 `ElseBranch` 吞掉（实测症状：触发进了堆栈却什么都没做）。
                    if (!string.IsNullOrEmpty(data.EventAreaSubCategories) || data.EventAreaDestroyedAlternative)
                    {
                        var am = EE?.TurnManagerRef?.AreaManagerRef;
                        string area = ctx.TargetAreaId;
                        if (string.IsNullOrEmpty(area) || am?.GetAreaInstance(area) == null) continue;
                        bool matches = data.EventAreaDestroyedAlternative && am.IsAreaDestroyed(area);
                        foreach (string sub in (data.EventAreaSubCategories ?? "").Split(','))
                            if (!string.IsNullOrWhiteSpace(sub) && am.AreaHasSubCategory(area, sub.Trim())) matches = true;
                        if (!matches) continue;
                    }
                    if (data.EventRequiresCardPlay && ctx.CausePlay?.IsCard != true) continue;
                    if (data.EventSubjectRequiresFaceUpCharacter
                        && !CardManager.IsFaceUpAreaCharacter(ctx.SourceCard ?? ctx.ContextCard)) continue;
                    if (data.SecretDuelParticipantOnly && !ctx.IsSecretDuelParticipant(card)) continue;
                    if (data.EventFaceDownOnly && !ctx.EventWasFaceDown) continue;
                    if (data.FirstMarkerThisTurnOnly && !ctx.IsFirstMarkerThisTurn) continue;
                    if (data.FirstSecretDuelWinThisTurnOnly && !ctx.IsFirstSecretDuelWinThisTurn) continue;
                    if (data.OwnLethalStrikeOnly && ctx.LethalStrikeSourceUid != card.UID) continue;
                    if (data.EventCausedByEnemy && (ctx.CausePlayerId is not (1 or 2)
                        || ctx.CausePlayerId == card.EffectiveControllerId)) continue;
                    if (data.SealedHostKind != TargetKind.None
                        && (ctx.SealedHost == null || CardManager.MapInstanceToTargetKind(ctx.SealedHost) != data.SealedHostKind)) continue;
                    if (!string.IsNullOrEmpty(data.SealedHostRelation))
                    {
                        int hostSeat = ctx.SealedHost?.EffectiveControllerId ?? -1;
                        if (hostSeat <= 0 || data.SealedHostRelation switch
                            {
                                "本方" => hostSeat != card.EffectiveControllerId,
                                "敌方" => hostSeat == card.EffectiveControllerId,
                                _ => true,
                            }) continue;
                    }
                    // 【BQ 批4B·BQ093】封印宿主卡属性筛选（`DeckSearchFilter` 语法，如 `"类别:附属;副名:圣甲虫产业"`）。
                    if (!string.IsNullOrEmpty(data.SealedHostFilter))
                    {
                        if (ctx.SealedHost == null || !DeckSearchFilter.Matches(data.SealedHostFilter, ctx.SealedHost))
                            continue;
                    }
                    // 【WM 批P·2026-11-19】宿主＝本卡（「每当有卡牌被封印在**本卡**上时」）：
                    // 身份判定用引用相等（同一实例），不看卡名——同名第二张不算。
                    if (data.SealedHostIsSelf && !ReferenceEquals(ctx.SealedHost, card)) continue;
                    if (data.SealedOnFriendlyCharacterOrAttachment)
                    {
                        var host = ctx.SealedHost;
                        if (host == null || host.EffectiveControllerId != card.EffectiveControllerId || host.IsCovert
                            || (host.EffectiveCategoryFlag & CardCategory.CharacterOrAttachment) == 0) continue;
                    }
                    if (data.SealedOnFriendlyCouncil)
                    {
                        var host = ctx.SealedHost;
                        if (host == null || host.EffectiveControllerId != card.EffectiveControllerId
                            || CardManager.MapInstanceToTargetKind(host) != TargetKind.Council) continue;
                    }
                    // 【BQ 批4A·BQ030】结附宿主大类与阵营门禁（`OnAttached` 专用；缺省空/None 对既有卡零影响）
                    if (data.AttachHostKind != TargetKind.None
                        && (ctx.AttachHost == null || !CardManager.AcceptsTargetKind(ctx.AttachHost, data.AttachHostKind))) continue;
                    if (!string.IsNullOrEmpty(data.AttachHostRelation))
                    {
                        int hostSeat = ctx.AttachHost?.EffectiveControllerId ?? -1;
                        if (hostSeat <= 0 || data.AttachHostRelation switch
                            {
                                "本方" => hostSeat != card.EffectiveControllerId,
                                "敌方" => hostSeat == card.EffectiveControllerId,
                                _ => true,
                            }) continue;
                    }
                    // 【BQ031】结附宿主附加筛选（如 "子类别:吸血鬼,忍者"；结附于地区时 AttachHost==null 不命中）
                    if (!string.IsNullOrEmpty(data.AttachHostFilter)
                        && (ctx.AttachHost == null || !DeckSearchFilter.Matches(data.AttachHostFilter, ctx.AttachHost)))
                        continue;
                    if (data.AttachHostMustBeInSourceArea && (string.IsNullOrEmpty(card.ZoneDetailId)
                        || ctx.AttachHost?.ZoneDetailId != card.ZoneDetailId)) continue;
                    if (data.RequireMarkerPlacedByController
                        && (!ctx.HasCausePlayer || ctx.CausePlayerId != card.EffectiveControllerId)) continue;
                    if (!string.IsNullOrEmpty(data.RequiredPlacedMarkerNames)
                        && !data.RequiredPlacedMarkerNames.Split(',').Any(name => name.Trim() == ctx.ExtraString)) continue;
                    int markerThreshold = data.RequiredPlacedMarkerThreshold;
                    if (!string.IsNullOrEmpty(data.RequiredPlacedMarkerThresholdExpr))
                    {
                        var valueContext = new EffectValueResolver.ValueContext { Source = card, ZoneManager = EE?.ZoneManagerRef };
                        if (EffectValueResolver.Evaluate(data.RequiredPlacedMarkerThresholdExpr, in valueContext,
                                out markerThreshold, out _) != EffectValueResolver.ValueEvalResult.Ok) continue;
                    }
                    if (markerThreshold > 0
                        && (ctx.SourceCard == null
                            || !ctx.SourceCard.Counters.TryGetValue(ctx.ExtraString ?? "", out int markerTotal)
                            || markerTotal < markerThreshold
                            || markerTotal - ctx.ExtraInt >= markerThreshold)) continue;
                    // 【BH 批4·BH010/011/055】放置来源能力标签门禁（OnMarkerPlaced 专用，如 "威名" 或 "声望,威名"）
                    if (!string.IsNullOrEmpty(data.RequiredPlacementSourceTags))
                    {
                        string srcTag = ctx.PlacementSourceTag ?? "";
                        bool tagMatched = false;
                        if (!string.IsNullOrEmpty(srcTag))
                        {
                            foreach (string raw in data.RequiredPlacementSourceTags.Split(','))
                            {
                                if (string.Equals(raw.Trim(), srcTag, System.StringComparison.Ordinal))
                                {
                                    tagMatched = true;
                                    break;
                                }
                            }
                        }
                        if (!tagMatched) continue;
                    }
                    // 【2026-11-28·成为目标】事件卡优先取 `CauseCard`（"指定了目标的那张牌"）：
                    // 该字段只有 `OnBecomeTarget` 会填，其余时机为 null ⇒ 行为逐字不变。
                    // 一批只广播一次。仅自指触发改用各自的事件卡，旁观效果仍读批次上下文。
                    bool discardSelfTrigger = discardedSelf && data.EventCardMustBeSelf;
                    var effectContextCard = discardSelfTrigger ? card : EventCardFor(data, ctx);
                    var gateEventCard = ctx.CauseCard ?? effectContextCard;
                    if (!MatchesEventCardGate(data, card, gateEventCard, ctx)) continue;
                    // 【2026-11-28·成为目标】事件**主体**门禁（"本方吸血鬼/法师"这类，与事件卡分开）
                    if (!MatchesEventSubjectGate(data, card, ctx)) continue;

                    // 规则1.5：触发对来源卡暗藏（背面朝上）状态的要求（核心需求：暗藏潜伏机制 / D27）
                    //  FaceUp    ：暗藏(IsCovert)时跳过；
                    //  CovertOnly：非暗藏(正面)时跳过；
                    //  Either    ：不限。
                    bool isCovert = batchFacts?.IsCovert ?? card.IsCovert;
                    if (data.TriggerCovertMode == CovertTriggerMode.FaceUp && isCovert)
                    {
                        GD.Print($"[Trigger] ⚠ {tmpl.CardName} 暗藏(背面)，跳过触发 {data.EffectId}（要求正面朝上）");
                        continue;
                    }
                    if (data.TriggerCovertMode == CovertTriggerMode.CovertOnly && !isCovert)
                    {
                        GD.Print($"[Trigger] ⚠ {tmpl.CardName} 正面朝上，跳过触发 {data.EffectId}（要求暗藏态）");
                        continue;
                    }

                    // 【LC 批B6·2026-11-08】「可以令其现身…但**仍需满足其忠诚需求**」（LC002 第 4 条）：
                    // 忠诚不满足 ⇒ **收集阶段就不收集**（否则玩家在排序窗里选了它、结算却什么都不发生）。
                    // 与结算侧（`EffectEngine` 的 Uncover 分支）**同源判据** `CanPayLoyalty`。
                    // 缺省 `false` ⇒ 全库既有 Uncover 触发逐字不变。
                    if (data.UncoverRequiresLoyalty && card.IsCovert)
                    {
                        var pmLoyalty = EE?.TurnManagerRef?.PlayerManagerRef;
                        if (pmLoyalty != null && tmpl != null && !pmLoyalty.CanPayLoyalty(card.ControllerId, tmpl, "现身"))
                        {
                            skippedCond++;
                            GD.Print($"[Trigger] ⏹ {tmpl.CardName} 忠诚需求不满足 → 不收集现身触发 {data.EffectId}");
                            continue;
                        }
                    }

                    // 【2026-10 用户口径·威名/声望】**未横置**才有词条：来源卡已横置 ⇒ 该条不收集
                    // （横置的角色不提供其词条；声望卡文亦明写"更多**未横置**的声望角色"）。
                    // 与暗藏模式门禁同层（收集期拦下 ⇒ 不进触发排序窗、不占次数）。
                    if (data.RequireSourceUntapped && (batchFacts?.IsTapped ?? card.IsTapped))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] ⏹ {tmpl.CardName} 已横置，跳过触发 {data.EffectId}（要求未横置）");
                        continue;
                    }

                    scanned++;

                    // 条件判定（反应触发用 ContextCard 作上下文，如 PlayedSorcery；
                    // ContextCard 为空时回落 SourceCard，见 TriggerContext.EffectiveContextCard）
                    // 威名触发(OnCombatWon)需传入 ctx.TriggeringPlayerId 供 WinnerIsSelf 判定（D1：Emit 时未填 SourceCard）。
                    // 同时传入 ctx.TargetAreaId 供 WinnerInSameArea 判定（Y 方案：获胜地区 == 本卡所在地区才入栈）。
                    // 【XQ010·2026-11-09】再传 ctx.CausePlayerId（致因玩家），供「对手的卡牌或能力令你弃掉」判定。
                    // 【2026-11-17】判定用的"玩家"：隐秘段参与者默认按**本卡控制者**（「若你的资产区…」），
                    // 但 `WinnerIsSelf`／`TriggerBySelf`／`TriggerByEnemy` 这类**事件当事人**谓词必须拿真实当事人，
                    // 否则参与者分支把两者压成同一个值 ⇒ 「若你赢得本次隐秘对抗」恒真。
                    int condPlayerId = (isDuelParticipant && !UsesEventPlayerSemantics(data.Condition?.Predicate))
                        ? card.ControllerId
                        : ctx.TriggeringPlayerId;
                    if (EE == null || !EE.EvaluateCondition(data.Condition?.Predicate, card, effectContextCard, effectContextCard, condPlayerId, ctx.TargetAreaId, data.Condition?.Param, ctx.CausePlayerId, batchFacts, deathEvent: ctx.DeathVersion))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] 触发条件不满足（EffectId={data.EffectId}, 来源={tmpl.CardName}, 事件={evt}），跳过");
                        continue;
                    }

                    // 【2026-09 修复·K23/A57·收集阶段次数门禁】触发类能力的次数上限（每回合/每局）必须
                    // **在收集阶段**就拦下：此前只在"结算前"检查 ⇒ 已达上限的触发仍会入堆叠
                    // （并弹触发排序窗 / 目标玩家窗），玩家看到的是"还能再发动一次"，只是结算时被跳过
                    // （用户实测 JC031 唤灵师："可以一回合内多次发动效果，虽然只有一次生效了，
                    //  但是需要后续直接不能发动"）。
                    // 判据与结算前的检查**同源**（`CardInstance.IsAbilityLimitReached` /
                    // `IsGameAbilityLimitReached`）；结算前那次保留为"同一批事件同时收集"的兜底。
                    if (data.MaxUsesPerTurn > 0 && card.IsAbilityLimitReached(data.EffectId, data.MaxUsesPerTurn))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] ⏹ 本回合次数已用尽（EffectId={data.EffectId}, 来源={tmpl.CardName}，" +
                                 $"已 {card.GetAbilityUsesThisTurn(data.EffectId)}/{data.MaxUsesPerTurn}）→ 不收集（不发动）");
                        continue;
                    }
                    if (data.MaxUsesPerGame > 0 && card.IsGameAbilityLimitReached(data.EffectId, data.MaxUsesPerGame))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] ⏹ 本局次数已用尽（EffectId={data.EffectId}, 来源={tmpl.CardName}，" +
                                 $"已 {card.GetAbilityUsesThisGame(data.EffectId)}/{data.MaxUsesPerGame}）→ 不收集（不发动）");
                        continue;
                    }

                    // 【P05·2026-11-13 用户裁定 R01】"下一次…时"的**机会门槛**（收集期）：
                    // 声明了 `ConsumeOpportunityId` 的触发＝某次发动许下的**一次性机会**的兑现者，
                    // 来源卡当前**没有**这个机会（未发动 / 已被上一次匹配消费 / 已到期）⇒ 不收集。
                    // 为什么门槛放在这里而不是 `Condition.Predicate`：结算时 `EffectEngine.ResolveEffectCore`
                    // 会**再判一次** `Condition`，而机会在**收集成功时就已经被消费**了 —— 若把"机会还在吗"
                    // 写进谓词，选"是"的那一次会在结算时被自己的消费判成不满足而整条吞掉（实测：不抓牌）。
                    // 故谓词只写事件语义（`WinnerIsSelf`：本方赢得本次调查对抗），机会门槛留在收集期。
                    if (!string.IsNullOrEmpty(data.ConsumeOpportunityId)
                        && !card.HasOpportunityThisTurn(data.ConsumeOpportunityId))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] ⏹ 无待兑现机会（EffectId={data.EffectId}, 来源={tmpl.CardName}，" +
                                 $"机会={data.ConsumeOpportunityId}）→ 不收集（不询问）");
                        continue;
                    }

                    // 【2026-09·K26 审计补口】阶段排除（`ExcludedPhases`）：与**候选侧**（`ActivateEligibility`）
                    // 和**权威侧**（`EffectEngine.ActivateAbility`）同解 —— 处于被排除的阶段时**不收集**该触发。
                    // 此前只在激活/结算侧判，触发类效果虽然当前没有卡声明该字段（审计确认），但属**潜在缺口**
                    // （声明了却仍会进排序窗、只在结算时被跳过，与 A76/A82 同款"收集期该拦而没拦"）。
                    if (PhaseGateRule.IsExcluded(data, EE?.TurnManagerRef))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] ⏹ 阶段排除（EffectId={data.EffectId}, 来源={tmpl.CardName}, 事件={evt}）→ 不收集");
                        continue;
                    }

                    // 【2026-09 修复·JC043】"**没有合法目标的效果不得加入触发排序窗口**"（用户实测）：
                    // 需要选目标、但当前**一个合法候选都没有** ⇒ 不收集（用户看到的"排序窗里躺着一条
                    // 点了也没法选目标"的条目就此消失）。候选枚举复用 TurnManager 的同一套实现。
                    // Death listeners collect the event now. A later action in this atomic operation
                    // may create a legal target before the shared trigger phase is dispatched.
                    bool targetsAtDispatch = evt == GameEvent.OnCardDied && EE?.TurnManagerRef?.IsAtomicLocked == true;
                    // 【D10 WM057·2026-11-28】`TargetSpec.Optional`（卡文「然后你**可以**…」）不参与本门禁：
                    // 一个候选都没有是**合法局面**（＝这一可选段什么都不做），不能因此把整条触发丢掉
                    // （旧实现连 WM057 必做的「遏制1」一起丢；复核 D10 实测）。
                    bool optionalTarget = data.Target?.AllowsEmptyTarget == true;
                    if (!optionalTarget && !targetsAtDispatch && !HasLegalTargetsFor(card, data, ctx, SourceAreaForSnapshot()))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] ⏹ 无合法目标（EffectId={data.EffectId}, 来源={tmpl.CardName}, 事件={evt}）→ 不收集（不进排序窗）");
                        continue;
                    }

                    // 【K1】动态值 X 预判（用户口径：X=0 时该效果**不算发动**）：
                    // 在**收集阶段**就用事件上下文求值，为 0（或表达式未登记/依赖未实现）→ 不收集该触发。
                    // 【2026-09·JC048 用户口径】`ValueAtResolve=true` 时**跳过本门禁**：该效果的 X 依赖
                    // "同时间另一条效果先结算"的结果（JC048 先放时间标志、再按地区标志数造成伤害），
                    // 收集发生在放标志**之前** ⇒ 首个准备步骤 X=0 会把整条伤害跳过（实测表现为
                    // "只有牺牲那一回合才造成伤害"）。此类效果留到结算时求值（为 0 则自然不做任何事）。
                    // 【S05·2026-12-03】**袭击 X 在收集时锁定**（响应前确定）。
                    // 卡文口径：现身触发是**一个完整效果**——先按触发时的 X 打这一下，再看这一下有没有打死声望角色。
                    // 旧实现收集期只为"X=0 不收集"求值一次然后丢弃，结算期再算一遍 ⇒ 响应窗口里对手把暴露从 2 降到 0
                    // 会让整次袭击变成"不发动"（用户反馈）。锁定值经 `EventAmount`（袭击不使用事件数量）送到结算期。
                    int lockedStrikeValue = -1;
                    if (EE != null && !string.IsNullOrWhiteSpace(data.ValueExpr) && !data.ValueAtResolve)
                    {
                        // 【BUG 修复·用户实测 JC083"效果完全没触发"】`ValueExpr="玩家选择"` 的取值**必须**发生在
                        // 结算阶段（`EffectEngine.ResolveEffectCore` 先弹数值输入窗、再重入结算）——
                        // 收集阶段永远"尚未取值"（`Blocked`）⇒ 原实现把这类触发整条丢掉，导致连数值窗都弹不出来。
                        // 故：**玩家选择型不参与收集阶段的动态值门禁**，留到结算时取值（取消/无 UI 时仍 fail-closed 不发动）。
                        if (Script.Manager.EffectEngine.IsPlayerChoiceValue(data))
                        {
                            GD.Print($"[Trigger] ↻ 动态值『玩家选择』延后到结算取值（EffectId={data.EffectId}, 来源={tmpl.CardName}）");
                        }
                        else
                        {
                            var st = EE.EvaluateDynamicValue(data, card, effectContextCard, ctx.TargetAreaId,
                                ctx.ExtraInt, out int collectedValue, out string dynReason);
                            if (st == EffectEngine.DynamicValueState.Blocked)
                            {
                                GD.Print($"[Trigger] ⏹ 动态值 X 不可用（EffectId={data.EffectId}, 来源={tmpl.CardName}）→ 不收集（不发动）：{dynReason}");
                                continue;
                            }
                            if (data.IsStrike && st == EffectEngine.DynamicValueState.Ok)
                            {
                                lockedStrikeValue = collectedValue;
                                GD.Print($"[Trigger] 🔒 袭击 X 收集时锁定＝{collectedValue}（EffectId={data.EffectId}, 来源={tmpl.CardName}）；"
                                       + "结算期不再重算（响应期间的暴露变化不影响本次袭击）");
                            }
                        }
                    }

                    // 【2026-11·K13 修正】"袭击X"**按来源逐条独立收集**（不再求和合并）：
                    // 用户口径："有多个袭击的角色进场的时候触发多次袭击，比如袭击2的角色获得了一个袭击1，
                    // 现身触发分别进行一次袭击2一次袭击1"；"纯授予也要拆多个独立袭击"。
                    // 故这里**不做任何特殊处理**——每条 `IsStrike` 的 `EffectData` 就像普通触发一样各成一条，
                    // 各自保留自己的 `StrikeAmount`（目标的独立选择、防御的独立吸收都依赖"分开结算"）。
                    // 运行期授予的袭击不在这里（它们没有 `EffectData`），由本卡循环结束后的
                    // `GrantedStrikeAmounts` 逐条合成，见下方。

                    StackEntry spellCopy = null;
                    if (data.Actions?.Any(a => a?.Verb == ActionVerb.CopyPlayedSpell) == true)
                    {
                        spellCopy = TurnManager.CaptureSpellEffect(ctx.CausePlay, listenerControllerId);
                        if (spellCopy == null) continue;
                    }

                    // 规则2：归属来源卡控制者（D32 修正：ControllerId 为窗口分组依据）
                    var inst = new StackEffectInstance
                    {
                        UID = StackEffectInstance.NewTriggerUid(),
                        Source = card,
                        OwnerPlayerId = listenerControllerId,
                        ControllerId = listenerControllerId,
                        EffectDataRef = data,
                        CheckTargetsBeforeTriggerOrder = targetsAtDispatch,
                        TargetCardUid = discardSelfTrigger ? card.UID : EventCardUidFor(data, ctx),
                        GateEventCardUid = gateEventCard?.UID,
                        // 手中被弃置时，弃置事件原区为手牌，墓地能力仍依靠当前墓地通过生效区门禁。
                        GateSourceZone = effectZoneAtTrigger.HasValue && effectZoneAtTrigger != card.CurrentZone &&
                            !EffectEngine.IsEffectActiveInZone(data, card) ? effectZoneAtTrigger : card.CurrentZone,
                        GateSourceVersion = card.VersionId,
                        GateDuelParticipant = isDuelParticipant,
                        GateEvent = evt.ToString(),
                        CausePlay = ctx.CausePlay,
                        CapturedSpellCopy = spellCopy,
                        HasValidTarget = true,
                        IsAreaTarget = isManeuver || WantsAreaTarget(data),   // 机动／显式声明地区目标
                        // 【K1】本次事件携带的数量（供"X＝此次弃牌的数量"等求值）
                        // 【S05·2026-12-03】袭击改用收集时锁定的 X（袭击不使用"事件数量"这个通道）；
                        // 但**固定点数袭击**（`KeywordEffects.Strike(N)`，无 `ValueExpr`）没有可锁的值，
                        // `lockedStrikeValue` 保持 -1 ⇒ 回落到 `ExtraInt`，旧路径逐字不变。
                        EventAmount = data.IsStrike && lockedStrikeValue >= 0
                            ? lockedStrikeValue
                            : ctx.ExtraInt,
                        // 对抗获胜方玩家 ID 透传（"X对抗获胜"类触发：威名等）。
                        // 经 PushTriggerToStack 落入 StackEntry.WinnerId，最终 ResolveEffect(winnerId) 供 WinnerIsSelf 判定。
                        WinnerId = ctx.TriggeringPlayerId,
                        // 对抗获胜地区 UID 透传（Y 方案：威名等需要在收集阶段即按地区过滤的触发）。
                        // 经 PushTriggerToStack 落入 StackEntry.TargetAreaId，最终供 WinnerInSameArea 判定。
                        TargetAreaId = ctx.TargetAreaId,
                        // 【触发语义】"触发时所在地区"（死亡=死亡时所处地区 / 进场=进入的地区 / 赢取=被赢取地区）：
                        // 供"本地区"取候选与结算复检使用，避免用已离场来源的 null ZoneDetailId 当基准。
                        // 【JZ016·2026-11-27】**无事件主体的触发**（每回合开始/准备步骤等广播）同样要抓快照：
                        // 收集是同步发生的，此刻来源的场上落点就是"触发那一刻"的地区；不填的话结算时来源
                        // 已被牺牲/移动 ⇒ `GenerateToken{…,"本地区"}` 报"落点无效"、整条**静默不生成**。
                        // 【2026-11-28】改走 `SourceAreaForSnapshot()`：事件主体取历史事实，**旁听者取自身地区**
                        //（旧写法无条件优先 `ctx.SourceAreaAtTrigger` ⇒ 跨地区旁听时「本地区」错读事件地）。
                        SourceAreaAtTrigger = SourceAreaForSnapshot(),
                    };
                    // 【P05·2026-11-13 用户裁定 R01】"下一次…时"的**机会消费**：本触发被**收集成功**就消费掉
                    // （位置＝`collected.Add` 之前 ⇒ 早于 `ConfirmPrompt` 询问，也早于触发排序窗）：
                    //  · 玩家之后选"否"（不入堆叠）**不返还**——卡文"当**你赢得下一次**…时"已用掉这次机会；
                    //  · 对手获胜时条件（`WinnerIsSelfAndHasOpportunity`）不满足 ⇒ 根本走不到这里，机会保留。
                    // 不用 `MaxUsesPerTurn=1` 冒充的原因见 `CardInstance` 的 P05 段。
                    if (!string.IsNullOrEmpty(data.ConsumeOpportunityId))
                    {
                        bool consumed = card.TryConsumeOpportunityThisTurn(data.ConsumeOpportunityId);
                        GD.Print($"[Trigger] 🎯 消费机会『{data.ConsumeOpportunityId}』"
                                 + $"（EffectId={data.EffectId}, 来源={tmpl.CardName}）→ {(consumed ? "已消费" : "未持有（异常：条件应已挡住）")}");
                    }
                    if (keepDuelCards)
                    {
                        ctx.DuelShownReturn.Hold(listenerControllerId);
                        inst.DuelShownReturn = ctx.DuelShownReturn;
                    }
                    else if (isSecretDuelEnded && ctx.DuelShownReturn?.Holds(card) == true)
                    {
                        inst.DuelShownReturn = ctx.DuelShownReturn;
                    }
                    collected.Add(inst);
#if DEBUG
                    OnTestCollected?.Invoke(inst);
#endif
                    if (timing == EffectTiming.OnCardDied && ReferenceEquals(card, ctx.SourceCard))
                        for (int repeat = 0, repeats = EE?.ExtraDeathTriggerCount(card, ctx.DeathBatchListeners) ?? 0;
                             repeat < repeats; repeat++)
                            collected.Add(inst.CopyForAdditionalTrigger());
                    GD.Print($"[Trigger] 触发收集: EffectId={data.EffectId}, 来源={tmpl.CardName}, 控制者=P{card.ControllerId}, 事件={evt}");
                }

                if (keepDuelCards) continue;
                // 【2026-11·K13 修正】运行期授予的袭击：**每个授予来源各成一条独立触发**。
                // 卡面自带的袭击已由上面的 `EffectDataList` 扫描逐条收集（不再合并）；
                // 授予的没有 `EffectData`，故按 `GrantedStrikeAmounts` 逐条合成（一条 = 一次授予的点数）。
                // 例：袭击2（自带）+ 授予袭击1 ⇒ 两条：袭击2、袭击1；两次授予袭击1 ⇒ 两条袭击1。
                // 仅在"现身触发"且该卡是事件主体时合成（现身袭击＝该角色自己现身）。
                if (timing == EffectTiming.UncoverTrigger && card == ctx.SourceCard
                    && card.GrantedStrikeAmounts.Count > 0 && !IsGrantedTriggerLocked(card, "袭击"))
                {
                    var grantedStrikes = card.GrantedStrikeAmounts;
                    for (int gi = 0; gi < grantedStrikes.Count; gi++)
                    {
                        int amount = grantedStrikes[gi];
                        if (amount <= 0) continue;
                        var grantedData = Script.Data.Effects.KeywordEffects.Strike(amount);
                        grantedData.EffectId = $"Keyword_袭击_授予{gi}";
                        collected.Add(new StackEffectInstance
                        {
                            UID = StackEffectInstance.NewTriggerUid(),
                            Source = card,
                            OwnerPlayerId = card.EffectiveControllerId,
                            ControllerId = card.EffectiveControllerId,
                            EffectDataRef = grantedData,
                            TargetCardUid = ctx.ContextCard?.UID ?? "",
                            HasValidTarget = true,
                            IsAreaTarget = false,
                            EventAmount = ctx.ExtraInt,
                            WinnerId = ctx.TriggeringPlayerId,
                            TargetAreaId = ctx.TargetAreaId,
                            SourceAreaAtTrigger = ctx.SourceAreaAtTrigger,
                        });
                        GD.Print($"[Trigger] 【K13 袭击·授予来源】{tmpl.CardName}：独立收集一条 **袭击{amount}**（第 {gi + 1} 个授予来源）");
                    }
                }

                // 【P3·K13】运行期授予的**触发类关键词**参与触发收集（如 JC024 授予的【机动】、JC089 授予的【威名】）：
                // 卡面固有的关键词由上面的 `EffectDataList` 扫描收集；运行期授予的没有对应 EffectData，
                // 故在此**合成**该关键词的触发形态模板（`KeywordEffects.RuntimeTriggerTemplates`），
                // 并复用同一套判定（生效区 / 暗藏模式 / 条件）。卡面已固有该关键词时跳过（避免与上方扫描重复）。
                if (keywords == null) continue;
                foreach (var kv in keywords)
                {
                    var template = kv.Value;
                    if (template == null || template.Timing != timing) continue;
                    if (!card.HasKeyword(kv.Key)) continue;                    // 未被授予（运行期关键字集合）
                    if (FamousKeywordRule.IsFamousAbility(template)) continue;
                    if (IsGrantedTriggerLocked(card, kv.Key)) continue;
                    // ⚠ 用 `HasUnconditionalInherentKeyword` 而**不是** `HasInherentKeyword`：
                    // 后者只看 `ContinuousGrants`、**完全不看 `PrereqSpec`**，于是"自己持续授予自己"的
                    // 带前提词条被误判成"卡面印刷词条、已由上方扫描收集"——而上方的 `EffectDataList` 扫描
                    // 只认**该 timing 真的有 EffectData**（`Renown()` 之类），持续授予天然没有
                    // ⇒ **两头落空，词条永不触发**（2026-11-22 用户实测：JZ032 在已毁灭地区
                    // `HasKeyword("声望")=true`、`HasActiveKeyword=true`，但势力对抗结束后一枚势力标志都不放）。
                    // 判据与 NP42 同源（`HasActiveKeyword` 的模板回退也已改成无条件版）：
                    // 带前提的授予只能在运行期账本里判，本通道正是那份账本的下游。
                    if (tmpl.HasUnconditionalInherentKeyword(kv.Key)) continue;   // 真·卡面固有 → 已由上方扫描收集
                    if (!EffectEngine.IsEffectActiveInZone(template, card, zoneAtTrigger)) { skippedZone++; continue; }
                    if (template.TriggerCovertMode == CovertTriggerMode.FaceUp && (batchFacts?.IsCovert ?? card.IsCovert)) continue;
                    if (template.TriggerCovertMode == CovertTriggerMode.CovertOnly && !(batchFacts?.IsCovert ?? card.IsCovert)) continue;
                    // 【2026-10 用户口径·未横置才有词条】运行期授予的关键词触发**同一门禁**
                    // （与上方"卡面固有触发"的收集循环同款；缺这条 ⇒ JC089 授予的【威名】在宿主横置时仍会触发）。
                    // 【SYS-01 补项】同批同时死亡的监听者按离场前事实判（与上方主循环同口径）。
                    if (template.RequireSourceUntapped && (batchFacts?.IsTapped ?? card.IsTapped))
                    {
                        skippedCond++;
                        GD.Print($"[Trigger] ⏹ {tmpl.CardName} 已横置，跳过运行期授予的【{kv.Key}】触发 {template.EffectId}（要求未横置）");
                        continue;
                    }
                    if (EE == null || !EE.EvaluateCondition(template.Condition?.Predicate, card, conditionCard,
                            conditionCard, ctx.TriggeringPlayerId, ctx.TargetAreaId))
                    {
                        skippedCond++;
                        continue;
                    }
                    var synth = CloneKeywordTemplate(template, $"Keyword_{kv.Key}");
                    var grantedTrigger = new StackEffectInstance
                    {
                        UID = StackEffectInstance.NewTriggerUid(),
                        Source = card,
                        OwnerPlayerId = listenerControllerId,
                        ControllerId = listenerControllerId,
                        EffectDataRef = synth,
                        TargetCardUid = ctx.ContextCard?.UID ?? "",
                        GateEventCardUid = conditionCard?.UID,
                        GateSourceZone = zoneAtTrigger.HasValue && !EffectEngine.IsEffectActiveInZone(template, card)
                            ? zoneAtTrigger : card.CurrentZone,
                        GateSourceVersion = card.VersionId,
                        GateEvent = evt.ToString(),
                        HasValidTarget = true,
                        IsAreaTarget = (timing == EffectTiming.ManeuverTrigger) || WantsAreaTarget(synth),   // 机动／显式声明地区目标
                        EventAmount = ctx.ExtraInt,
                        WinnerId = ctx.TriggeringPlayerId,
                        TargetAreaId = ctx.TargetAreaId,
                        SourceAreaAtTrigger = SourceAreaForSnapshot(),
                    };
                    // 两种合法机动只留一次。保留授予条目，避免印刷条目的结算前提使本已成立的授予失效。
                    int existingManeuverIndex = isManeuver ? collected.FindIndex(trigger =>
                        ReferenceEquals(trigger.Source, card) && trigger.EffectDataRef?.Timing == EffectTiming.ManeuverTrigger) : -1;
                    if (existingManeuverIndex >= 0)
                        collected[existingManeuverIndex] = grantedTrigger;
                    else
                        collected.Add(grantedTrigger);
                    GD.Print($"[Trigger] 【K13 关键词触发】{tmpl.CardName}：运行期授予的【{kv.Key}】按 `{timing}` 收集");
                }

                // 传闻统一合成触发，卡面词条与授予使用相同的来源区及入墓致因门禁。
                CollectInherentKeywordTriggers(evt, timing, ctx, card, zoneAtTrigger, isEventSubject, collected);
            }
            if (areaMatches == null)
            {
                firstMatches.Clear();
                _idleMatches = firstMatches;
            }

            if (keepDuelCards)
            {
                foreach (var trigger in collected) CaptureTriggerIdentity(trigger);
                if (collected.Count > 0) RunTriggerPhase(collected);
                return;
            }

            // 【秘社批次·2026-10 用户口径】**秘社卡的"首个准备步骤触发"必须入堆叠**：
            // 用户原文："MSJC016 触发效果是第一个准备步骤触发，**需要入堆叠**，现在没有入堆叠直接结算了"。
            // 秘社的触发列表挂在 `CouncilTemplate.TurnStartEffectList`（不在 `PlayerTemplate.EffectDataList` 里，
            // 上面的实例扫描自然扫不到），故必须在此**显式合成** `StackEffectInstance` 并交给同一个
            // `RunTriggerPhase`（触发排序窗口 → 入堆叠 → 让过 → 结算），不得再走"直接 `ResolveEffect` 结算"。
            // 时机门禁＝效果自身的 `Timing == 本次事件时机`（当前只有 `OnTurnStarted`），
            // 一次性（"在**第一个**回合的准备步骤"）由 `TurnManager.DoPrepare` 的 `TurnCount == 1` 把关。
            CollectCouncilTurnStartTriggers(timing, ctx, collected);

            // 【LC 秘社批1·2026-11-08·MSLC02】秘社的**事件型触发**（"当你赢取一个地区时…"）走同一个收集器：
            // 上面那个只承担"首个准备步骤"一次性时机，每回合都发生的秘社触发必须从 `StaticEffectList` 收集。
            CollectCouncilEventTriggers(timing, ctx, collected);
            CollectCoreAreaWinnerTrigger(timing, ctx, collected);

            // 【P3·一次性待触发承诺】把"本回合中，当你…下一次…时，你可以…"类承诺在**时机出现时**兑现一次：
            // 承诺由 `EffectEngine.RegisterPending` 登记（效果声明 `EffectData.Pending`），此处按
            // "时机一致 ∧ 归属玩家 == 本次事件相关玩家"取用，并**立即消费**（"下一次"只兑现一次；
            // 与玩家最终是否执行动作无关）。兑现出来的触发与普通触发**同一条管线**（排序窗 → 入堆叠 → 让过 → 结算）。
            var pendings = EE?.CollectPending(timing, ctx.TriggeringPlayerId);
            if (pendings != null)
            {
                foreach (var rec in pendings)
                {
                    var spec = rec.Spec;
                    if (spec?.Actions == null || spec.Actions.Count == 0) { EE.ConsumePending(rec); continue; }
                    var pendingData = new Script.Data.Effects.EffectData
                    {
                        EffectId = $"Pending_{timing}_{rec.Source?.UID}",
                        Timing = timing,
                        Condition = new Script.Data.Effects.EffectCondition { Predicate = "Always" },
                        Target = new Script.Data.Effects.TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = spec.Actions,
                        Forced = !spec.Optional,          // 卡文"你可以" → 非强制（可在排序窗放弃）
                        Duration = "瞬时",
                        FaqNote = "一次性承诺兑现（本回合下一次…）",
                    };
                    collected.Add(new StackEffectInstance
                    {
                        UID = StackEffectInstance.NewTriggerUid(),
                        Source = rec.Source,
                        OwnerPlayerId = rec.ControllerId,
                        ControllerId = rec.ControllerId,
                        EffectDataRef = pendingData,
                        TargetCardUid = ctx.ContextCard?.UID ?? "",
                        HasValidTarget = false,
                        IsAreaTarget = false,
                        WinnerId = ctx.TriggeringPlayerId,
                        TargetAreaId = ctx.TargetAreaId,
                    });
                    EE.ConsumePending(rec);
                    GD.Print($"[Trigger] 📜 承诺兑现：{rec.Source?.PlayerTemplate?.CardName} 在「{timing}」时机（收集为触发）");
                }
            }

            // 【JC124·构筑级全局触发】"只要这张牌一开始加入玩家卡组就能触发"的触发（构筑级登记）：
            // 与普通触发共用同一条管线，故直接并入本批收集结果（判定复用 `EffectEngine.EvaluateCondition`）。
            if (DeckLevelCollector != null)
            {
                var deckLevel = DeckLevelCollector(timing, ctx, EE);
                if (deckLevel != null && deckLevel.Count > 0)
                {
                    collected.AddRange(deckLevel);
                    GD.Print($"[Trigger] 事件 {evt} 构筑级（卡组级）触发收集：{deckLevel.Count} 条");
                }
            }

            // 【地区卡·批次3·DQ016】洛杉矶「持续：该地区上所有角色的**声望能力额外触发一次**」：
            // 用户 2026-11-02 口径："声望的多次触发上，所有声望效果加入堆叠时**将两条声望效果加入堆叠**"。
            // 实现＝收集完成后把该地区内的每条**声望触发**（条件谓词 `RenownMajorityInSameArea`）**再复制一条**，
            // 与原件并入同一批 ⇒ 排序窗口里是两条声望效果（可分别放弃/入堆叠），
            // 落地上限由 `EffectEngine.GetPlacementDedupCap` 在同一地区放宽到 2（"可以添加两个标记"）。
            // 只复制**声望**，不复制其它 `OnPowerCombatEnded` 监听者（卡文只说"声望能力"）。
            if (timing == EffectTiming.OnPowerCombatEnded && EE != null && EE.AreaHasRenownDouble(ctx.TargetAreaId))
            {
                var duplicated = new List<StackEffectInstance>();
                foreach (var t in collected)
                {
                    if (t?.EffectDataRef?.Condition == null) continue;
                    if (!string.Equals(t.EffectDataRef.Condition.Predicate, "RenownMajorityInSameArea",
                            System.StringComparison.Ordinal)) continue;
                    duplicated.Add(new StackEffectInstance
                    {
                        UID = StackEffectInstance.NewTriggerUid(),
                        Source = t.Source,
                        OwnerPlayerId = t.OwnerPlayerId,
                        ControllerId = t.ControllerId,
                        EffectDataRef = t.EffectDataRef,
                        TriggerTimestamp = t.TriggerTimestamp,
                        HasValidTarget = t.HasValidTarget,
                        IsAreaTarget = t.IsAreaTarget,
                        EventAmount = t.EventAmount,
                        WinnerId = t.WinnerId,
                        TargetAreaId = t.TargetAreaId,
                        SourceAreaAtTrigger = t.SourceAreaAtTrigger,
                    });
                }
                if (duplicated.Count > 0)
                {
                    collected.AddRange(duplicated);
                    GD.Print($"[Trigger] 【DQ016】地区 {ctx.TargetAreaId} 的声望能力额外触发一次 → 追加 {duplicated.Count} 条声望效果入堆叠");
                }
            }

            // 【S06·2026-11-14】**统一盖章：封印宿主的事件事实锁**。
            // 收集侧有十余处 `collected.Add(new StackEffectInstance{…})`，逐个补字段必然漏（且以后新增时机还会漏），
            // 故在此处（所有分支汇合点、任何入栈与排序窗之前）按事件上下文统一盖上：
            // `OnSealed` 的宿主 UID ＋ 封印发生时的版本，随条目一直带到结算，生效前复核。
            // 未锁（非封印事件/宿主为空）⇒ 不盖 ⇒ 旧路径逐字不变。
            if (ctx?.SealedHostRef != null && ctx.SealedHostRef.IsLocked)
            {
                foreach (var inst in collected)
                    if (inst != null) inst.SealedHostLock = ctx.SealedHostRef.Clone();
                GD.Print($"[Trigger] 事件 {evt} 为 {collected.Count} 条效果盖章封印宿主锁 {ctx.SealedHostRef}");
            }

            foreach (var trigger in collected)
            {
                if (trigger == null) continue;
                CaptureTriggerIdentity(trigger);
                var eventCard = ctx.EffectiveContextCard;
                if (eventCard != null && trigger.TargetCardUid == eventCard.UID)
                    trigger.ContextVersionAtCollection = eventCard.VersionId;
                if (ctx.DeathVersion != null && ctx.SourceCard != null && trigger.TargetCardUid == ctx.SourceCard.UID)
                    trigger.DeathVersion = ctx.DeathVersion;
            }

#if !GODOT_WEB
            GD.Print($"[Trigger] 事件 {evt} 扫描完成: 扫描={scanned}, 区域过滤跳过={skippedZone}, 条件不满足={skippedCond}, 收集={collected.Count}");
#endif
            if (collected.Count == 0) return;

            // 【NP40·2026-11-17】**统一盖章：本次事件的标志名**（与上面 S06 同一收口位置、同一理由：
            // 收集侧有十余处 `collected.Add`，逐个补字段必漏）。只对 `OnMarkerPlaced` 盖，其余时机保持 null。
            // 消费者：`CopyCounter` 的 `"$本次标志"`（CQ023「额外放置一个**相同类别**的指示物标志」）。
            if (timing == EffectTiming.OnMarkerPlaced && !string.IsNullOrEmpty(ctx?.ExtraString))
            {
                foreach (var inst in collected)
                    if (inst != null) inst.EventMarker = ctx.ExtraString;
            }

            // 【NP40·2026-11-17】**屏蔽"我自己这条效果"**（CQ023 FAQ：断钢剑的强制触发不会被自身触发）。
            // `SuppressEffectKey = "卡UID#EffectId"`：由 `CopyCounter` 放置标志时下发，只挡那一条。
            // **不要**改成"整条事件不发"——那会静默吃掉其它卡对"标志被放置"的合法反应。
            if (!string.IsNullOrEmpty(ctx?.SuppressEffectKey))
            {
                int before = collected.Count;
                collected.RemoveAll(t => t == null || string.Equals(
                    $"{t.Source?.UID}#{t.EffectDataRef?.EffectId}", ctx.SuppressEffectKey, System.StringComparison.Ordinal));
                if (before != collected.Count)
                    GD.Print($"[Trigger] 事件 {evt}：按 {ctx.SuppressEffectKey} 屏蔽自触发 {before - collected.Count} 条");
            }

            // 进场/现身触发：直接入堆叠（无排序窗口，走 PushTriggerForCard 委托）
            if (DirectPushEvents.Contains(evt))
            {
                if (PushTriggerForCard == null)
                {
                    GD.Print($"[TriggerRegistry] ⚠ 未注入 PushTriggerForCard，进场/现身触发 {evt} 跳过");
                    return;
                }
                foreach (var inst in collected)
                {
                    // 传 ContextCard（可能为 null）而非 conditionCard：
                    // 入栈目标/箭头只应指向真实的"被作用对象"，不能因回落而误指向进场卡自身。
                    PushTriggerForCard(inst.Source, timing, ctx.ContextCard);
                }
                GD.Print($"[Trigger] {evt} 直接入堆叠完成（{collected.Count} 条）");
                return;
            }

            // 反应/机动触发：走标准排序窗口 → 入栈 → 双方让过
            RunTriggerPhase(collected);
        }

        private void CollectCoreAreaWinnerTrigger(EffectTiming timing, TriggerContext ctx, List<StackEffectInstance> collected)
        {
            if (timing != EffectTiming.OnAreaWon) return;
            int seat = ctx.TriggeringPlayerId;
            var source = CoreAreaEffectSource?.Invoke(seat);
            if (source?.PlayerTemplate?.EffectDataList == null) return;
            foreach (var effect in source.PlayerTemplate.EffectDataList)
            {
                if (effect?.Timing != timing) continue;
                collected.Add(new StackEffectInstance
                {
                    UID = StackEffectInstance.NewTriggerUid(), Source = source, EffectDataRef = effect,
                    OwnerPlayerId = seat, ControllerId = seat, WinnerId = seat, TargetAreaId = ctx.TargetAreaId,
                });
            }
        }

        /// <summary>
        /// 【状态触发·2026-11-10】"**条件达成即触发**"的收集入口（**不是事件驱动**，没有 `GameEvent`）。
        ///
        /// 由 `TurnManager.TryEvaluateStateTriggers` 在**局面收尾**（堆叠已空且原子锁已解）调用，
        /// 语义与卡文对得上：条件从"不成立"变为"成立"的那一刻，效果入堆叠（强制触发 ⇒ `Forced=true`）。
        ///
        /// 与 <see cref="HandleEvent"/> 的关系：**共用同一条管线**（`RunTriggerPhase` 排序窗 → 入堆叠 → 让过 → 结算），
        /// 差别只在"什么时候收集"（这里是局面重算，那里是事件广播）与"命中判据"（这里是条件谓词）。
        ///
        /// 三条必须守住的东西：
        ///  ① **已触发标记在入堆叠之前写入**（`StateTriggerRule.MarkFired`）：入堆后放标志/转变会再触发一次
        ///     局面收尾重算，晚写就会重复收集 ⇒ 无限循环（用户最容易被这个坑住，而且不报错）；
        ///  ② 谓词走**白名单**（`StateTriggerRule.IsAllowedPredicate`）：`EvaluateCondition` 的 `default` 恒真，
        ///     未登记谓词必须在这里拦下，不能让"写错名字"变成"永远达成"；
        ///  ③ 与事件型触发同款门禁一条不少：文本抹除 / 生效区 / 能力封锁 / 合法目标 / 阶段排除 / 次数上限。
        ///     少一条的表现都是"看着像触发、结算却什么都不做"或"进了排序窗却没法选目标"。
        /// </summary>
        public void EvaluateStateTriggers()
        {
            if (GetAllInstances == null || RunTriggerPhase == null) return;
            var ctx = new TriggerContext();
            var collected = new List<StackEffectInstance>();
            int scanned = 0;

            foreach (var card in GetAllInstances())
            {
                if (card == null) continue;
                var stateEffects = card.PlayerTemplate?.EffectDataList ?? card.CouncilTemplate?.StaticEffectList;
                int stateCount = stateEffects?.Count ?? 0;
                int firstState = 0;
                while (firstState < stateCount && !StateTriggerRule.IsStateTrigger(stateEffects[firstState])) firstState++;
                if (firstState == stateCount) continue;
                string cardName = card.Template?.CardName ?? card.UID;
                // 与事件触发同款：文本框被抹除 ⇒ 失去效果（JC101 口径），不参与收集
                if (EE?.IsTextBlank(card) == true) continue;

                for (int i = firstState; i < stateCount; i++)
                {
                    var data = stateEffects[i];
                    if (!StateTriggerRule.IsStateTrigger(data)) continue;

                    // 记账键先算出来：已触发过就整条跳过（这是"不无限循环"的**唯一**守卫）
                    string key = StateTriggerRule.KeyOf(data);
                    if (StateTriggerRule.HasFiredKey(card, key)) continue;

                    // 生效区：与事件触发同一判据（角色默认争夺区、附属默认附属区，`Scope` 显式声明者按声明）
                    if (EE == null || !Script.Manager.EffectEngine.IsEffectActiveInZone(data, card, null))
                        continue;

                    // 能力封锁（XQ001 类）：被封的卡不产生任何触发，"发动不了"≠"发动了没效果"
                    if (EE?.IsAbilityLocked(card, "触发") == true)
                    {
                        GD.Print($"[StateTrigger] ⛔ {cardName} 的「触发」能力被封锁 → 不收集 {data.EffectId}");
                        continue;
                    }

                    string predicate = data.Condition?.Predicate;
                    if (!StateTriggerRule.IsAllowedPredicate(predicate))
                    {
                        GD.PrintErr($"[StateTrigger] ⚠ {cardName} 的状态触发 {data.EffectId} 谓词「{predicate}」"
                                    + "未登记为状态条件 → 不触发（fail-closed，见 StateTriggerRule.AllowedPredicates）");
                        continue;
                    }

                    // 条件求值：**上下文卡＝来源卡自身**（状态条件说的都是"此卡/你"，
                    // 没有"某个被打出的目标"这回事；传 null 会让部分谓词读不到控制者而误判）。
                    if (!EE.EvaluateCondition(predicate, card, card, card, -1, null, data.Condition?.Param))
                        continue;

                    // 阶段排除（`ExcludedPhases`）：与候选侧/权威侧同解，被排除的阶段不收集
                    if (PhaseGateRule.IsExcluded(data, EE?.TurnManagerRef))
                        continue;

                    // 次数上限（每回合/每局）：与事件触发同口径，收集阶段就拦下
                    if (data.MaxUsesPerTurn > 0 && card.IsAbilityLimitReached(data.EffectId, data.MaxUsesPerTurn))
                        continue;
                    if (data.MaxUsesPerGame > 0 && card.IsGameAbilityLimitReached(data.EffectId, data.MaxUsesPerGame))
                        continue;

                    // 无合法目标的效果不入堆（否则排序窗里躺着一条点了也没法选目标的条目）
                    if (!HasLegalTargetsFor(card, data, ctx, card.ZoneDetailId))
                    {
                        GD.Print($"[StateTrigger] ⏹ {cardName} 的状态触发 {data.EffectId} 无合法目标 → 不收集");
                        continue;
                    }

                    scanned++;
                    collected.Add(new StackEffectInstance
                    {
                        UID = StackEffectInstance.NewTriggerUid(),
                        Source = card,
                        OwnerPlayerId = card.EffectiveControllerId,
                        ControllerId = card.EffectiveControllerId,
                        EffectDataRef = data,
                        TargetCardUid = "",
                        HasValidTarget = true,
                        IsAreaTarget = false,
                        EventAmount = 0,
                        WinnerId = -1,
                        TargetAreaId = null,
                        SourceAreaAtTrigger = card.ZoneDetailId,
                    });
                    GD.Print($"[StateTrigger] 条件达成：{cardName} 的 {data.EffectId}（{predicate}）→ 入堆");
                }
            }

            if (collected.Count == 0) return;

            // 🔴 必须在 RunTriggerPhase 之前记账：入堆后结算里放标志/转变会再次触发局面收尾重算，
            //    晚写 ⇒ 同一条件被重复收集（无限循环）。玩家中途放弃（非强制）时也不回滚 —— 保守优先。
            foreach (var inst in collected)
            {
                CaptureTriggerIdentity(inst);
                StateTriggerRule.MarkFired(inst.Source, inst.EffectDataRef);
            }

            GD.Print($"[StateTrigger] 本轮收集 {collected.Count} 条状态触发（扫描={scanned}）");
            RunTriggerPhase(collected);
        }
    }
}
