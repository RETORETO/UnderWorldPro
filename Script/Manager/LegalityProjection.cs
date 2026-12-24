using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Manager
{
    /// <summary>
    /// 【P2·合法性投影】服务端为某个查看者预先算好"操作合法性"（可发动 / 合法目标），随快照下发。
    ///
    /// 目的（消灭两套判定）：客户端原先自己调 `CardManager.IsLegalPlayTarget` / `ActivateEligibility.CanActivate`
    /// 做提前判断。这些函数本身是**同一份实现**，但客户端要把服务端全部输入投影齐（本局 PlayerManager、
    /// 静止标记、运行时授予、候选范围…）才能得到同解，漏一项就漂移（JC005 有【心】被挡、JC001 装备结附被放行…）。
    /// 改为服务端算好候选集合下发后：
    ///   · 客户端只做"渲染 + 成员判断"，不再需要自己拼输入；
    ///   · 候选范围由服务端决定（客户端不再有自己的枚举范围，消除"只扫争夺区"这类结构性缺口）；
    ///   · 规则实现只剩服务端一份，新增限制/状态天然同步。
    ///
    /// 纪律：本类**只调用**生产规则函数（IsLegalPlayTarget / CanActivate / IsLegalActivateTarget），
    /// 不复制任何判定逻辑；客户端在无投影时退回调用同一批函数（见 ArenaOl 的包装方法）。
    /// </summary>
    public static class LegalityProjection
    {
        /// <summary>为 viewerPlayerId 生成合法性投影；viewerPlayerId &lt;= 0 或依赖缺失时返回 null（客户端将退回本地判定）。</summary>
        public static GameViewSnap Build(CardManager cm, PlayerManager pm, TurnManager tm, ZoneManager zm,
            int viewerPlayerId, PlayerActionService playerActions = null, bool includeQuickResponseForecast = true)
        {
            if (cm == null || pm == null || tm == null || zm == null || viewerPlayerId <= 0) return null;

#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using var legalAudit = new FrameAuditSpan("audit.legal");
#endif
            using var projection = (tm.EffectEngineRef ?? EffectEngine.Instance)?.JoinReadOnlyProjection();
            var view = new GameViewSnap
            {
                ViewerPlayerId = viewerPlayerId,
                ActionCues = new(),
                PayableRevealUids = new List<string>(),
                PassDestination = tm.PreviewPassDestination(viewerPlayerId),
                PassBeforeNextContest = tm.ShouldPassBeforeNextContest(viewerPlayerId),
                PlayLockedByStack = tm.IsStackLockedByNonResponsivePlay(),
            };
            if (tm.PriorityPlayerId == viewerPlayerId && !tm.IsAtomicLocked && tm.StackManagerRef?.IsEmpty == false)
                view.StackAuraGrants = (tm.EffectEngineRef ?? EffectEngine.Instance)?.ReadVisibleStackAuraGrants();

            // 候选池：争夺区 + 附属区 + 秘社 + **资产区** + **墓地**。
            // 与单机 `Arena.BeginSorceryTargetSelection` / 联机事务卡选目标窗口的候选范围一致，
            // 由服务端统一决定，客户端不再各自枚举。
            // 【K14】补 资产区/墓地：供"消灭目标附属或资产"（JC107）等以资产/墓地为目标的卡选到目标。
            var areaCards = cm.GetAreaCards() ?? new List<CardInstance>();
            var attachments = zm.GetZoneCards(CardZone.AttachedZone, 0);
            var councils = zm.GetZoneCards(CardZone.CouncilZone, 0);
            var assets1 = zm.GetZoneCards(CardZone.AssetZone, 1);
            var assets2 = zm.GetZoneCards(CardZone.AssetZone, 2);
            var assets = viewerPlayerId switch
            {
                1 => assets1,
                2 => assets2,
                _ => zm.GetZoneCards(CardZone.AssetZone, viewerPlayerId),
            };
            var handCards = zm.GetZoneCards(CardZone.Hand, viewerPlayerId);
            var graveyard = zm.GetGraveyardCards(viewerPlayerId);
            // 暗藏排序只改候选副本，发动列表保留原区域顺序。
            // Read each bucket once per projection. Keep the unfiltered graveyard
            // for activation checks, and apply headquarters privacy to targets only.
            var firstGrave = viewerPlayerId == 1 ? graveyard : zm.GetGraveyardCards(1);
            var secondGrave = viewerPlayerId == 2 ? graveyard : zm.GetGraveyardCards(2);
            var candidates = new List<CardInstance>(areaCards.Count + attachments.Count + councils.Count
                + assets1.Count + assets2.Count + firstGrave.Count + secondGrave.Count + zm.StackProjectionCount);
            candidates.AddRange(areaCards);
            candidates.AddRange(attachments);
            zm.ApplyCovertDisplayOrder(candidates, card => card);
            foreach (var card in candidates)
                if (CardManager.IsCovertOnFieldForPaidReveal(card) && card.EffectiveControllerId != viewerPlayerId
                    && CovertInspectRule.CanViewerSeeCardFace(card, viewerPlayerId, cm))
                    view.InspectableCovertUids.Add(card.UID);
            candidates.AddRange(councils);
            candidates.AddRange(assets1);
            candidates.AddRange(assets2);
            ZoneManager.AppendGraveyardTargets(candidates, firstGrave, viewerPlayerId);
            ZoneManager.AppendGraveyardTargets(candidates, secondGrave, viewerPlayerId);
            zm.AppendStackForProjection(candidates);

            if (includeQuickResponseForecast && tm.CanEnterBasicActionMask(viewerPlayerId))
            {
                int opponent = 3 - viewerPlayerId;
                foreach (var source in candidates)
                {
                    if (source == null || source.ControllerId != opponent || source.IsHidden || source.IsCovert || source.IsPlanFaceDown ||
                        source.CurrentZone is not (CardZone.AreaZone or CardZone.AttachedZone or CardZone.CouncilZone
                            or CardZone.AssetZone or CardZone.Graveyard)) continue;
                    foreach (var effect in EnumerateActivationEffects(source))
                    {
                        if (effect.ActivateWindow?.StartsWith("快速", System.StringComparison.Ordinal) != true) continue;
                        if (source.CurrentZone == CardZone.AssetZone && effect.Scope != ZoneScope.AssetZone ||
                            source.CurrentZone == CardZone.Graveyard && effect.Scope != ZoneScope.Graveyard) continue;
                        foreach (var response in QuickResponseForecast.Describe(effect, effect.Cost, source.UID,
                            source.AttachedTo?.ZoneDetailId ?? source.ZoneDetailId))
                        {
                            if (!ActivateEligibility.CanForecastQuickResponse(source, effect, tm, pm, cm, opponent)) break;
                            bool lastUse = response.ExpendsEffect ||
                                source.IsAbilityLimitReached(effect.TurnUseKey(opponent), effect.MaxUsesPerTurn - 1) ||
                                source.IsGameAbilityLimitReached(effect.EffectId, effect.MaxUsesPerGame - 1);
                            (view.OpponentQuickResponses ??= new()).Add(response with { ExpendsEffect = lastUse });
                        }
                    }
                }
            }

            // ---------- 1) 打出的合法卡目标（事务/附属/角色的"卡目标"）----------
            // 【K27】"墓地行动"（`PlayableFromGraveyard`）：墓地中声明该标志的卡**同为可打出源**
            // （"就如同其在你的手上一样"）→ 也为其枚举合法卡目标，供客户端拖拽/选择。
            // 通常只有手牌可以打出。遇到额外来源再复制，保留原手牌列表供发动能力枚举。
            var playSources = handCards;
            void AddPlaySource(CardInstance extra)
            {
                if (ReferenceEquals(playSources, handCards))
                {
                    playSources = new List<CardInstance>(handCards.Count + 4);
                    playSources.AddRange(handCards);
                }
                playSources.Add(extra);
            }
            var core = zm.GetCoreCharacter(viewerPlayerId);
            if (tm.TryQuoteCorePlayForProjection(viewerPlayerId, core, out var coreQuote))
            {
                view.CorePlayUids.Add(core.UID);
                AddPlaySource(core);
            }
            // 【JZ-F03·2026-11-24】**墓地可打出源＝印刷 `PlayableFromGraveyard` ∪ 效果授予的
            // `PlayPermissionZone`**（JZ052 大维齐尔迈哈穆德「你可以从墓地中正面打出【死】领域的角色牌」、
            // CQ014 盖罗涅类"许可受前提门控"）。旧写法只认印刷标志 ⇒ 效果授予的卡在投影里没有来源记录：
            // 客户端 `PlayTargets` 里查不到它、墓地面板双击也不给操作（用户报障"JZ052 在场，墓地里的
            // 【死】角色双击没反应"）。
            // 权威判定仍是同一份 `EffectEngine.HasPlaySourcePermission`（本类只调用生产规则函数）；
            // 结论逐**座位**投影（`GraveyardPlayUids`），客户端只做成员判断、不重算前提。
            bool GraveyardSourceAuthorized(CardInstance c)
                => c?.PlayerTemplate != null
                   && (c.PlayerTemplate.PlayableFromGraveyard
                       || tm.EffectEngineRef?.HasPlaySourcePermission(c, viewerPlayerId) == true);

            foreach (var gy in graveyard)
                if (GraveyardSourceAuthorized(gy))
                {
                    // 字段语义＝「该查看者**实际**可从墓地打出的卡」（两种来源合一），
                    // 客户端只做成员判断；印刷标志保留为离线/旧快照的兜底判据。
                    view.GraveyardPlayUids.Add(gy.UID);
                    AddPlaySource(gy);
                }

            var sealedCards = zm.GetZoneCards(CardZone.SealedZone, 0);
            foreach (var sealedCard in sealedCards)
                if (tm.EffectEngineRef?.HasPlaySourcePermission(sealedCard, viewerPlayerId) == true)
                {
                    view.SealedPlayUids.Add(sealedCard.UID);
                    AddPlaySource(sealedCard);
                }

            // 【WM086·2026-12-01】**资产区可打出源**：`PlayPermissionZone="资产区"`（WM086 隔空御物
            // 「若你操控超能力者，可从本方资产区打出」）。与墓地/封印同一条权威判据，结论逐座位投影
            // （`AssetPlayUids`）。同时把它并入 `playSources` ⇒ 下面的 `PlayTargets` 会为它枚举合法卡目标
            // （WM086 的目标是「你墓地中的装备附属牌」，客户端必须从投影里拿到候选，不能自己算）。
            foreach (var asset in assets)
                if (tm.EffectEngineRef?.HasPlaySourcePermission(asset, viewerPlayerId) == true)
                {
                    view.AssetPlayUids.Add(asset.UID);
                    if (!tm.CheckAssetPlayPreparation(viewerPlayerId, asset, out string reason))
                        view.AssetPlayBlockReasons[asset.UID] = reason;
                    AddPlaySource(asset);
                }

            if (core != null) view.Offer(core.UID, false, view.CorePlayUids.Contains(core.UID));
            bool quoteNormalPlay = tm.PriorityPlayerId == viewerPlayerId && !tm.IsAtomicLocked;
            var facts = quoteNormalPlay ? new TurnManager.ProjectedPlayFacts(view.PlayLockedByStack) : null;
            CardManager.ProjectedTarget[] targetFacts = null;
            var playAreas = tm.AreaManagerRef?.GetOrderedAreaUids();
            foreach (var hand in playSources)
            {
                if (hand?.PlayerTemplate == null) continue;
                bool quick = tm.HasQuickPlayPermission(hand);
                if (quick) view.QuickPlayUids.Add(hand.UID);
                var entry = new PlayTargetSnap
                {
                    SourceUid = hand.UID,
                    ChoicePending = playerActions?.IsPlayFlowPending(hand.UID) == true,
                    NormalPlayBlocked = quoteNormalPlay && (!tm.CanOfferNormalPlayForProjection(viewerPlayerId, hand.UID, facts, quick) ||
                        !tm.HasAvailableProjectedPlayMode(hand) ||
                        tm.AnnouncedHandPlacementCandidates(viewerPlayerId, hand, out _) is { Count: 0 } ||
                        (hand.PlayerTemplate.ExtraCost is { CounterDiscount: { } counters, CounterDiscountOptional: false } cost &&
                         TurnManager.ExtraCostAppliesNow(cost, hand) &&
                         tm.EffectEngineRef?.GetCounterCostCandidates(hand, counters).Count == 0)),
                };
                // 与 TurnManager.PlayCard 的 4.2、4.3 共用判据。只约束正面打出，不限制秘密派遣。
                if (playAreas != null && tm.EffectEngineRef is { } engine)
                {
                    var template = hand.PlayerTemplate;
                    bool limited = template.EffectDataList.Any(e => !string.IsNullOrWhiteSpace(e?.PlayAreaSubCategory));
                    bool character = (template.CategoryFlag & CardCategory.Character) != 0;
                    if (limited || character)
                    {
                        // null means all areas. For unrestricted characters only
                        // allocate a result when the first blocked area is encountered.
                        List<string> legal = limited ? new(playAreas.Count) : null;
                        for (int i = 0; i < playAreas.Count; i++)
                        {
                            var area = playAreas[i];
                            if ((limited && !engine.IsLegalPlayAreaTarget(area, template)) ||
                                (character && engine.IsEntryBlockedByOrgRule(hand, area)))
                            {
                                if (legal == null)
                                {
                                    legal = new(playAreas.Count);
                                    for (int j = 0; j < i; j++) legal.Add(playAreas[j]);
                                }
                                continue;
                            }
                            legal?.Add(area);
                        }
                        entry.LegalAreaUids = legal;
                        entry.OptionalArea = limited && !character && engine.IsLegalPlayAreaTarget(null, template);
                    }
                }
                if (quoteNormalPlay && !entry.NormalPlayBlocked) entry.SacrificeDiscount = tm.QuoteSacrificeDiscount(viewerPlayerId, hand);
                if (hand == core && view.CorePlayUids.Contains(hand.UID))
                    entry.CorePayment = new CorePaymentSnap(coreQuote.OrdinaryMana, coreQuote.RestTotal, coreQuote.MinRenown, coreQuote.MaxRenown);
                view.PlayTargets.Add(entry);
                void OfferPlay()
                {
                    if (hand == core || hand.IsHidden) return;
                    bool response = hand.PlayerTemplate.CanPlayAsResponse() || quick;
                    // Ordinary hand characters and attachments retain the existing drag hints.
                    if (hand.CurrentZone == CardZone.Hand && !response &&
                        (hand.PlayerTemplate.CategoryFlag & CardCategory.Sorcery) == 0) return;
                    bool available = quoteNormalPlay && !view.PlayLockedByStack && !entry.NormalPlayBlocked &&
                        !entry.ChoicePending && !view.AssetPlayBlockReasons.ContainsKey(hand.UID) &&
                        (entry.OptionalArea || entry.LegalAreaUids is not { Count: 0 }) &&
                        entry.MinimumPlayMana is int amount && amount <= pm.GetAvailableMana(viewerPlayerId);
                    view.Offer(hand.UID, response, available);
                }
                // 费用和可选地区仍需投影，只有卡牌目标枚举可以跳过。
                if (!CardManager.RequiresCardTarget(hand.PlayerTemplate))
                {
                    if (quoteNormalPlay && !entry.NormalPlayBlocked)
                        entry.MinimumPlayMana = tm.QuoteMinimumPlayMana(viewerPlayerId, hand);
                    OfferPlay();
                    continue;
                }
                int actingPlayerId = hand.CurrentZone == CardZone.SealedZone ? viewerPlayerId : -1;
                targetFacts ??= new CardManager.ProjectedTarget[candidates.Count];
                for (int index = 0; index < candidates.Count; index++)
                {
                    var t = candidates[index];
                    if (t == null || t == hand) continue;
                    if (t.IsDying) continue;   // 【触发语义】正在死亡的卡不再是合法目标（与 GetLocalZoneTargets 同判据）
                    if (cm.IsLegalRequiredPlayTarget(hand, t, actingPlayerId, ref targetFacts[index]))
                    {
                        entry.TargetUids.Add(t.UID);
                        if (quoteNormalPlay && !entry.NormalPlayBlocked
                            && tm.QuoteMinimumPlayMana(viewerPlayerId, hand, t) is int mana)
                            entry.MinimumPlayMana = entry.MinimumPlayMana.HasValue
                                ? System.Math.Min(entry.MinimumPlayMana.Value, mana) : mana;
                        if (quoteNormalPlay && !entry.NormalPlayBlocked && tm.QuoteTargetPayment(viewerPlayerId, hand, t) is int amount)
                            (entry.TargetCosts ??= new Dictionary<string, int>())[t.UID] = amount;
                    }
                }
                OfferPlay();
            }

            // ---------- 2) 可发动 + 3) 激活类效果的合法目标 ----------
            foreach (var card in EnumerateViewerFieldCards(sealedCards, viewerPlayerId, areaCards, attachments,
                councils, handCards, graveyard, assets))
            {
                if (card.ControllerId == viewerPlayerId && CardManager.IsCovertOnFieldForPaidReveal(card))
                {
                    if (tm.PaidRevealBlockReason(card) is string reason)
                    {
                        view.PaidRevealBlockedUids.Add(card.UID);
                        (view.PaidRevealBlockReasons ??= new())[card.UID] = reason;
                    }
                    if (card.PlayerTemplate?.ExtraCost == null)
                        view.BasicPaidRevealQuotes[card.UID] = tm.QuoteBasicPaidReveal(card) ?? -1;
                    bool reveal = tm.CanAffordPaidReveal(viewerPlayerId, card);
                    view.Offer(card.UID, true, reveal);
                    if (reveal)
                        view.PayableRevealUids.Add(card.UID);
                }

                // 可发动：与客户端高亮/拖拽起手同一门禁，**测试/投影不设任何放宽**。
                // （`ignoreAtomicLock` 已于 2026-11-03 撤销：最终态快照恒在锁外生成，锁内只有
                //   "逐人决策中间态"快照，而那一刻玩家本就该冻结 —— 显示不可发动是真相。）
                // 【2026-11-17·R01】**必须按查看者判"谁在发动"**：投影是逐座位生成的
                // （`Build(viewerPlayerId)`），而"双方可发动"的卡（XQ022）不属于查看者时，
                // 若发动者仍取 `PriorityPlayerId`，那么"优先权在 P1"时 P2 那份投影也会把它标成可发动
                // ⇒ P2 视角亮绿框却按不动（用户实测：F1/F2 切视角后 XQ022 高亮不随视角更新）。
                bool activatable = false;

                // 【WM010·2026-11-30】**付费推进**：判据与 `TurnManager.AdvancePlan` 同一份
                //（`CanAdvancePlan` 已含阶段/行动权/原子锁/归属秘社/费用），客户端只做成员判断。
                if (card.PlayerTemplate?.CanAdvance == true && card.ControllerId == viewerPlayerId)
                {
                    bool advance = tm.CanAdvancePlan(viewerPlayerId, card.UID, out _);
                    view.Offer(card.UID, false, advance);
                    if (advance) view.AdvancePlanUids.Add(card.UID);
                }

                // 【2026-09 修复·JC019 宿主无法拖拽】"能否用拖拽表达"由服务端算一次并投影：
                // 客户端拿不到"运行期授予"表（服务端 EffectEngine 才有），
                // 故必须把结论（含 EffectId）下发，否则客户端的 `GetAllActivateAbilities` 只有模板项
                // ⇒ JC019 授予宿主的能力在客户端**不可见**（拖拽起手直接 return false）。
                var abilities = ActivateEligibility.GetAllActivateAbilities(card);
                bool canDrag = ActivateEligibility.TryFindDragAbility(abilities, out var dragAbility);
                var effects = card.PlayerTemplate != null ? abilities : EnumerateActivationEffects(card);
                foreach (var e in effects)
                {
                    if (e == null) continue;
                    // 【2026-11-01 收敛】**不再**用"前置不满足就不下发"来表达置灰（那只是 12 条门禁里的 1 条）：
                    // 全部能力都下发，并逐条带上服务端权威结论 `Activatable`（与 `CanActivate` 同一实现
                    // `CanActivateEffect`）。客户端据此精确置灰，不再自己拼规则（客户端没有 EffectEngine）。
                    // 时序门禁照实反映（不放宽）：最终态快照在锁外生成，锁内快照对应"玩家本就该冻结"的时刻。
                    bool effectActivatable = ActivateEligibility.CheckActivateEffect(
                        card, e, tm, pm, cm, out string blockReason, viewerPlayerId);
                    // 同一判据同时供卡牌高亮和逐能力置灰使用。运行期授予的机动触发
                    // 仍须下发，但不计入玩家卡的主动能力（与 CanActivate 一致）。
                    if (effectActivatable && (card.PlayerTemplate == null ||
                        e.Timing is EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated))
                        activatable = true;
                    if (!card.IsCovert && !card.IsHidden && EffectEngine.IsEffectActiveInZone(e,card)
                        && (!card.IsPlanFaceDown || card.ControllerId == viewerPlayerId)
                        && (card.ControllerId == viewerPlayerId || ActivateEligibility.IsBothSidesActivatable(e))
                        && e.Timing is EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated or EffectTiming.CouncilActivated)
                        view.Offer(card.UID, ActivateEligibility.IsQuickActionWindow(e.ActivateWindow), effectActivatable);
                    var engine = tm.EffectEngineRef ?? EffectEngine.Instance;
                    int payer = ActivateEligibility.IsBothSidesActivatable(e) ? viewerPlayerId : card.ControllerId;
                    bool useRenown = effectActivatable && e.RenownAltCost > 0 &&
                        engine?.HasRenown(payer, e.RenownCost + e.RenownAltCost) == true;
                    var fixedPayment = effectActivatable ? FixedActivationPayment(engine, card, e, payer) : null;
                    view.ActivationAbilities.Add(new ActivationAbilitySnap
                    {
                        SourceUid = card.UID,
                        EffectId = e.EffectId,
                        FixedPayment = fixedPayment,
                        LegalAreaUids = effectActivatable && e.NeedsAreaTarget && e.Target?.NeedsSelection != true
                            ? engine?.GetLegalAreaTargets(card, e, null) : null,
                        PaymentOptions = effectActivatable && payer == viewerPlayerId && fixedPayment == null && engine != null
                            ? ActivationMaterialOptions(engine, card, e, payer, pm.GetAvailableMana(payer)) : null,
                        ManaPayment = effectActivatable && e.RenownAltCost > 0 ? useRenown ? 0 : e.Cost : null,
                        RenownPayment = effectActivatable ? e.RenownCost + (useRenown ? e.RenownAltCost : 0) : 0,
                        Draggable = canDrag && ReferenceEquals(dragAbility, e),
                        Label = string.IsNullOrEmpty(e.FaqNote) ? e.EffectId : e.FaqNote,
                        Activatable = effectActivatable,
                        BlockReason = effectActivatable ? null : blockReason,
                        NeedsSelection = e.Target?.NeedsSelection == true,
                        TargetKindValue = (int)(e.Target?.Kind ?? TargetKind.None),
                        PlayerTarget = PlayerTargetPool.IsPlayerSpec(e.Target),
                    });
                    if (e.Target == null || !e.Target.NeedsSelection) continue;
                    var entry = new AbilityTargetSnap { SourceUid = card.UID, EffectId = e.EffectId };
                    foreach (var t in candidates)
                    {
                        // 【2026-10 用户口径·JC108】声明"目标含自身"（`Target.CanTargetSelf`）的能力，
                        // **来源卡本身也是合法目标** ⇒ 投影必须一并下发，否则客户端拿不到"自己"这个候选
                        // （`IsLegalActivateTarget` 本就按 CanTargetSelf 放行，此处跳过自身会与之分叉）。
                        if (t == null) continue;
                        if (t == card && e.Target?.CanTargetSelf != true) continue;
                        if (ActivateEligibility.IsLegalActivateTarget(card, e, t, cm, pm))
                            entry.TargetUids.Add(t.UID);
                    }
                    if (entry.TargetUids.Count > 0) view.AbilityTargets.Add(entry);
                }
                if (activatable) view.ActivatableUids.Add(card.UID);
            }

            // ---------- 4) 地区行动能力（双击地区发动）----------
            // 【2026-11-02·参照玩家卡标准】玩家卡的可发动走 `ActivatableUids`（服务端结论），地区卡此前
            // 完全没有对应条目 ⇒ 客户端只能自己粗筛、也无法显示不可发动的原因。这里按同一标准补齐：
            // 可发动与否**只由服务端算一次**，客户端只负责显示 + 上行意图。
            var ee = tm.EffectEngineRef ?? EffectEngine.Instance;
            var am = tm.AreaManagerRef;
            if (ee != null && am != null)
            {
                var areaUids = playAreas;
                if (areaUids != null)
                {
                    foreach (var areaUid in areaUids)
                    {
                        if (string.IsNullOrEmpty(areaUid)) continue;
                        int surcharge = ee.DeployCovertExtraCost(viewerPlayerId, areaUid);
                        if (surcharge != 0) (view.DeployCosts ??= new())[areaUid] = System.Math.Max(0, 1 + surcharge);
                        var declared = ee.GetAreaActivatedEffect(areaUid);   // 该地区是否声明了「行动」能力
                        if (declared == null) continue;
                        var ok = ee.GetAreaActivatableEffect(areaUid, viewerPlayerId, out string blockReason);
                        view.Offer(areaUid, ActivateEligibility.IsQuickActionWindow(declared.ActivateWindow), ok != null);
                        view.AreaAbilities.Add(new AreaAbilitySnap
                        {
                            AreaUid = areaUid,
                            EffectId = declared.EffectId,
                            Activatable = ok != null,
                            BlockReason = ok != null ? null : (blockReason ?? "不可发动"),
                            TapAreaCharacterCost = declared.TapAreaCharacterCost,
                            UsesThisTurn = ee.AreaAbilityUsesThisTurn(areaUid, declared.EffectId, viewerPlayerId),
                            MaxUsesPerTurn = declared.MaxUsesPerTurn,
                        });
                    }
                }
            }

            return view;
        }

        private static List<ActivationCostOptions> ActivationMaterialOptions(EffectEngine engine, CardInstance source,
            EffectData effect, int seat, int mana)
        {
            var options = new List<ActivationCostOptions>();
            bool Add(ActivationCostSlot slot, IEnumerable<CardInstance> cards, ActionVerb verb, int amount,
                bool excludesTarget = false, bool split = false, string marker = null)
            {
                var candidates = cards.Where(card => card != null && (!card.IsCovert || card.ControllerId == seat) &&
                    !SnapshotFilter.IsHiddenFor(global::ZoneManager.ProjectCard(card, card.CurrentZone, card.OwnerId), seat))
                    .Select(card => new ActivationPaymentSnap(card.UID, verb, marker,
                    split ? engine.GetMarkerCountOnCard(card, effect.CounterCost) : marker == null ? 0 : amount)).ToList();
                if ((split ? candidates.Sum(card => card.Count) : candidates.Count) < (marker != null && !split ? 1 : amount))
                    return false;
                options.Add(new ActivationCostOptions(slot, amount, split, excludesTarget, candidates));
                return true;
            }

            if (effect.SacrificeCost is { } sacrifice && !Add(ActivationCostSlot.Sacrifice,
                engine.GetSacrificeCandidates(source, sacrifice), ActionVerb.Sacrifice, 1)) return null;
            if (effect.SacrificeManyCost is { } many && !Add(ActivationCostSlot.SacrificeMany,
                engine.GetSacrificeCandidates(source, many.Detail ?? new SacrificeCostSpec()), ActionVerb.Sacrifice,
                System.Math.Max(1, many.Count))) return null;
            if (!string.IsNullOrEmpty(effect.TapCharacterCostFilter) && !Add(ActivationCostSlot.TapCharacter,
                engine.GetTapCharacterCostCandidates(source, effect, seat), ActionVerb.Tap, 1)) return null;
            if (effect.CardCost is { } cost)
            {
                var verb = cost.AsDiscard ? ActionVerb.Discard : cost.CostAction?.Verb;
                if (!cost.Mandatory || verb is not (ActionVerb.Tap or ActionVerb.Discard or ActionVerb.MoveToZone or
                    ActionVerb.Seal or ActionVerb.Sacrifice) || !Add(ActivationCostSlot.Cards,
                    engine.GetCardCostCandidates(source, cost, null, seat), verb.Value,
                    System.Math.Max(1, cost.Count), cost.ExcludeTargetCard)) return null;
            }
            if (effect.CounterCost is { } counter && (counter.Markers?.Count != 1 || counter.Amount <= 0 ||
                !string.IsNullOrEmpty(counter.MoveSourceToZone) || counter.RequiresAllocation && !counter.SplitAmountAcrossCards ||
                !Add(ActivationCostSlot.Markers, engine.GetCounterCostCandidates(source, counter), ActionVerb.RemoveCounter,
                    counter.Amount, split: counter.SplitAmountAcrossCards, marker: counter.Markers[0]))) return null;
            if (effect.VariableManaCost)
                options.Add(new ActivationCostOptions(ActivationCostSlot.VariableMana, System.Math.Max(0, mana - effect.Cost),
                    false, false, null));
            return options.Count > 0 ? options : null;
        }

        private static List<ActivationPaymentSnap> FixedActivationPayment(EffectEngine engine, CardInstance source,
            EffectData effect, int seat)
        {
            if (engine == null || effect.VariableManaCost || effect.RenownAltCost > 0 || effect.RenownCost > 0) return null;
            var payments = new List<ActivationPaymentSnap>();
            bool VisibleToPayer(CardInstance card) => card != null &&
                (card.CurrentZone == CardZone.Hand && card.OwnerId == seat ||
                 card.CurrentZone is CardZone.CouncilZone or CardZone.AssetZone or CardZone.AreaZone or CardZone.AttachedZone &&
                 (!card.IsCovert && !card.IsPlanFaceDown || card.ControllerId == seat));
            if (effect.SacrificeCost is { } sacrifice)
            {
                var targets = engine.GetSacrificeCandidates(source, sacrifice);
                if (targets.Count != 1 || !VisibleToPayer(targets[0])) return null;
                payments.Add(new ActivationPaymentSnap(targets[0].UID, ActionVerb.Sacrifice));
            }
            if (effect.SacrificeManyCost is { } many)
            {
                var targets = engine.GetSacrificeCandidates(source, many.Detail ?? new SacrificeCostSpec());
                if (targets.Count != System.Math.Max(1, many.Count) || targets.Any(card => !VisibleToPayer(card))) return null;
                payments.AddRange(targets.Select(card => new ActivationPaymentSnap(card.UID, ActionVerb.Sacrifice)));
            }
            if (!string.IsNullOrEmpty(effect.TapCharacterCostFilter))
            {
                int payer = ActivateEligibility.IsBothSidesActivatable(effect) ? seat : source.ControllerId;
                var targets = engine.GetTapCharacterCostCandidates(source, effect, payer);
                if (targets.Count != 1 || !VisibleToPayer(targets[0])) return null;
                payments.Add(new ActivationPaymentSnap(targets[0].UID, ActionVerb.Tap));
            }
            if (effect.CardCost is { } cards)
            {
                if (!cards.Mandatory || cards.ExcludeTargetCard) return null;
                var verb = cards.AsDiscard ? ActionVerb.Discard : cards.CostAction?.Verb;
                if (verb is not (ActionVerb.Tap or ActionVerb.Discard or ActionVerb.MoveToZone or ActionVerb.Seal or ActionVerb.Sacrifice)) return null;
                var targets = engine.GetCardCostCandidates(source, cards, null, seat);
                if (targets.Count != System.Math.Max(1, cards.Count) || targets.Any(card => !VisibleToPayer(card))) return null;
                payments.AddRange(targets.Select(card => new ActivationPaymentSnap(card.UID, verb.Value)));
            }
            if (effect.CounterCost is { } counters)
            {
                if (counters.Markers?.Count != 1 || counters.Amount <= 0 ||
                    !string.IsNullOrEmpty(counters.MoveSourceToZone)) return null;
                var targets = engine.GetCounterCostCandidates(source, counters);
                if (counters.SplitAmountAcrossCards)
                {
                    if (targets.Any(card => !VisibleToPayer(card))) return null;
                    var amounts = targets.Select(card => (card.UID, Amount: engine.GetMarkerCountOnCard(card, counters))).ToArray();
                    if (amounts.Length > 1 && amounts.Sum(row => row.Amount) != counters.Amount) return null;
                    if (amounts.Sum(row => row.Amount) < counters.Amount) return null;
                    payments.AddRange(amounts.Select(row => new ActivationPaymentSnap(row.UID, ActionVerb.RemoveCounter,
                        counters.Markers[0], System.Math.Min(counters.Amount, row.Amount))));
                }
                else
                {
                    if (counters.RequiresAllocation) return null;
                    if (targets.Count != 1 || !VisibleToPayer(targets[0])) return null;
                    payments.Add(new ActivationPaymentSnap(targets[0].UID, ActionVerb.RemoveCounter, counters.Markers[0], counters.Amount));
                }
            }
            if (payments.GroupBy(payment => payment.Uid)
                .Any(group => group.Count() > 1 && group.Any(payment => payment.Verb != ActionVerb.RemoveCounter))) return null;
            return payments.Count > 0 ? payments : null;
        }

        /// <summary>
        /// 查看者**需要看到/能操作**的场上卡（争夺区 + 附属区 + 秘社），与客户端高亮遍历范围一致。
        ///
        /// 【2026-11-16·XQ022】**额外纳入"对手控制、但声明了『双方玩家都能够发动此能力』的卡"**：
        /// 卡文（XQ022 州议员贝伦·希恩斯「快速行动1：横置或重置…双方玩家都能够发动此能力」）要求
        /// 对手也能看到高亮、点得动。旧实现只枚举查看者自己的卡 ⇒ 对手那张卡既不在 `ActivatableUids`
        /// 也不在 `ActivationAbilities` 里 ⇒ 客户端"点了没反应"（用户实测日志
        /// `双击激活忽略：… 控制者=1 ≠ 本方=2`）。
        /// 可发动性仍由 `ActivateEligibility.CanActivate` 逐条判定（它已按 `IsBothSidesActivatable`
        /// 放行"发动者≠控制者"），这里只解决"卡根本没被枚举到"。
        /// </summary>
        private static IEnumerable<CardInstance> EnumerateViewerFieldCards(List<CardInstance> sealedCards, int viewerPlayerId,
            List<CardInstance> areaCards, List<CardInstance> attachments, List<CardInstance> councils,
            List<CardInstance> handCards, List<CardInstance> graveyard, List<CardInstance> assets)
        {
            foreach (var c in areaCards)
                if (c != null && (c.ControllerId == viewerPlayerId || HasBothSidesAbility(c))) yield return c;
            foreach (var c in attachments)
                if (c != null && (c.ControllerId == viewerPlayerId || HasBothSidesAbility(c))) yield return c;
            foreach (var c in councils)
                if (c != null && (c.ControllerId == viewerPlayerId || HasBothSidesAbility(c))) yield return c;
            foreach (var c in sealedCards)
                if (c.ControllerId == viewerPlayerId && ActivateEligibility.HasCharacterSealScopedActivation(c)) yield return c;
            foreach (var c in graveyard)
                if (ActivateEligibility.HasGraveyardScopedActivation(c)) yield return c;
            foreach (var c in assets)
                if (ActivateEligibility.HasAssetScopedActivation(c)) yield return c;
            foreach (var c in handCards)
                if (ActivateEligibility.HasHandScopedActivation(c)) yield return c;
        }

        /// <summary>该卡是否有"双方玩家都能够发动"的激活能力（判定唯一实现＝`ActivateEligibility.IsBothSidesActivatable`）。</summary>
        private static bool HasBothSidesAbility(CardInstance card)
        {
            // 双方可发动的正面能力在潜伏后休眠。即使置灰，向对手发送效果 ID 也会暴露底牌。
            if (card == null || card.IsCovert || card.IsPlanFaceDown || card.IsHidden) return false;
            foreach (var e in EnumerateActivationEffects(card))
            {
                if (e == null) continue;
                if (e.Timing is not (EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated
                    or EffectTiming.CouncilActivated)) continue;
                if (ActivateEligibility.IsBothSidesActivatable(e)) return true;
            }
            return false;
        }

        /// <summary>一张卡的激活类效果（角色/附属 ActivationOptions 与秘社 ActivationOptions 统一枚举）。
        /// 【2026-09 修复·JC019】玩家卡侧改用 `ActivateEligibility.GetAllActivateAbilities`
        /// （**模板 ∪ 运行期授予**）——此前只读模板 `EffectDataList` ⇒ JC019 授予宿主的激活能力
        /// **完全不在投影里**（实测：宿主有 1 条授予能力，投影 `AbilityTargets` 为 0 条）。</summary>
        private static IEnumerable<EffectData> EnumerateActivationEffects(CardInstance card)
        {
            if (card == null) yield break;
            if (card.PlayerTemplate is PlayerCardData)
            {
                foreach (var e in ActivateEligibility.GetAllActivateAbilities(card))
                    if (e != null) yield return e;
                yield break;
            }
            if (card.CouncilTemplate is CouncilCardData council && council.ActivationOptions != null)
            {
                foreach (var opt in council.ActivationOptions)
                {
                    if (opt?.EffectDataList == null) continue;
                    foreach (var e in opt.EffectDataList)
                        if (e != null && e.Timing == EffectTiming.CouncilActivated) yield return e;
                }
            }
        }
    }
}
