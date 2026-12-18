using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private async Task ResolveSearchWithDestinationChoiceAsync(EffectAction action, CardInstance source, string area)
        {
            int player = EffectController(source);
            if (source == null || player is not (1 or 2) || IsDeckOnlySearchBlocked(action)) return;
            string localArea = SourceAreaDeclaredAsLocal(source);
            if (string.IsNullOrEmpty(localArea)) localArea = ResolveSearchArea(source, area);
            var areaManager = TurnManagerRef?.AreaManagerRef;
            if (areaManager == null || ZoneManagerRef == null) return;
            bool LegalHost(CardInstance card) => CardManager.IsFaceUpAreaCharacter(card) && !card.IsDying
                && !TargetValidity.BlocksTargeting(card, player);
            try
            {
                var cards = CollectSearchMatches(action, player, source);
                if (cards.Count == 0) return;
                var deckVersions = cards.ToDictionary(card => card.UID, card => card.VersionId);
                var req = new ChoiceRequest { PlayerId = player, SourceUid = source.UID,
                    RequestKind = ChoiceRequest.Kind.SelectDeckCard, ForceChoice = true, Prompt = "寻找一张牌" };
                foreach (var c in cards)
                { req.OptionUids.Add(c.UID); req.OptionLabels.Add(c.PlayerTemplate.CardName);
                  req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId)); }
                var response = await AskAsync(player, req);
                var picked = cards.FirstOrDefault(c => response?.Cancelled == false && c.UID == response.SelectedUid);
                if (picked == null) { MarkActionIneffective("Search", "检索选择非法"); return; }
                var hosts = areaManager.GetOrderedAreaUids().SelectMany(ZoneManagerRef.GetAllCardsInAreaIncludingAttached)
                    .Where(LegalHost).Distinct().ToList();
                var choice = new ChoiceRequest { PlayerId = player, SourceUid = source.UID,
                    RequestKind = ChoiceRequest.Kind.ForceChoice, ForceChoice = !action.AllowDeclineSearchDestination, Prompt = "选择检索牌的去向" };
                choice.SearchPayload = global::ZoneManager.ProjectCard(picked, picked.CurrentZone, player);
                choice.OptionUids.Add("手牌");
                if (hosts.Count > 0) choice.OptionUids.Add("封印");
                if (areaManager.GetAreaInstance(localArea) != null) choice.OptionUids.Add("暗藏进场");
                choice.OptionLabels.AddRange(choice.OptionUids);
                var result = await AskAsync(player, choice);
                string destination = result?.SelectedUid;
                if (result?.Cancelled == true || !choice.OptionUids.Contains(destination))
                { return; }
                CardInstance host = null;
                if (destination == "封印")
                {
                    hosts.RemoveAll(card => !LegalHost(card));
                    if (hosts.Count == 0) { MarkActionIneffective("Search", "无合法封印宿主"); return; }
                    var hostVersions = hosts.ToDictionary(card => card.UID, card => card.VersionId);
                    var targetReq = new ChoiceRequest { PlayerId = player, SourceUid = source.UID,
                        RequestKind = ChoiceRequest.Kind.SelectTarget, ForceChoice = true, Prompt = "选择封印的角色宿主",
                        SearchPayload = choice.SearchPayload };
                    foreach (var c in hosts) { targetReq.OptionUids.Add(c.UID); targetReq.OptionLabels.Add(c.PlayerTemplate.CardName); }
                    var hostChoice = await AskAsync(player, targetReq);
                    host = hosts.FirstOrDefault(card => hostChoice?.Cancelled == false && card.UID == hostChoice.SelectedUid
                        && hostVersions[card.UID] == card.VersionId && LegalHost(card));
                    if (host == null) { MarkActionIneffective("Search", "宿主选择失效"); return; }
                }
                if (destination == "暗藏进场" && areaManager.GetAreaInstance(localArea) == null)
                { MarkActionIneffective("Search", "缺进场地区"); return; }
                if (picked.CurrentZone != CardZone.Deck || picked.OwnerId != player || picked.VersionId != deckVersions[picked.UID])
                { MarkActionIneffective("Search", "检索牌已离开牌库或换版"); return; }
                ApplySearchDestination(picked, destination, "目标", source, host, localArea, sourceAreaAtTrigger: null);
            }
            finally { TurnManagerRef.ShuffleDeckOf(player); }
        }

        private void ResolveRandomHandDisposition(EffectAction action, CardInstance source, CardInstance target)
        {
            var players = ResolvePlayerSide(source, ArgAt(action, 0, "目标玩家"));
            foreach (int player in players)
            {
                var hand = ZoneManagerRef?.GetZoneCards(CardZone.Hand, player);
                if (hand == null || hand.Count == 0) continue;
                var chosen = hand[CovertShuffleRng.Next(hand.Count)];
                switch (ArgAt(action, 1, ""))
                {
                    case "封印自身":
                        if (source == null) { MarkActionIneffective("RandomHandDisposition", "无封印宿主"); return; }
                        SealAndReport(chosen, source, false); break;
                    case "展示置顶":
                        // 【JZ067·2026-11-24】本分支只在**没有网关**（单机/headless/测试）时到达：
                        // 联机由 `VerbNeedsGateway` 交给 `ResolveRevealThenPutOnTopAsync`——那里把
                        // "展示"与"移动"拆成两段，等展示结束回执后才把牌放到牌库顶（否则客户端
                        // 消费展示记录时模型已经迁移完，玩家根本看不到展示了哪张）。
                        // 无网关时"展示即结束"，两步合一与旧行为逐字一致。
                        RevealCardPublicly(chosen, player);
                        TurnManagerRef.ReturnCardToDeck(chosen, chosen.OwnerId, toTop: true); break;
                    default: MarkActionIneffective("RandomHandDisposition", "未登记落点"); return;
                }
                RecordActionOutcome(ActionVerb.RandomHandDisposition, 1, chosen);
            }
        }

        /// <summary>该动作是否是"随机展示一张手牌并置于拥有者牌库顶"（JZ067 的 `Args[1]="展示置顶"`）。</summary>
        private static bool IsRevealAndPutOnTop(EffectAction action)
            => string.Equals(ArgAt(action, 1, ""), "展示置顶", StringComparison.Ordinal);

        /// <summary>
        /// 【JZ067·2026-11-24】**"展示"与"移动"必须分成两段**（联机路径）。
        ///
        /// 缺陷：旧实现把 `RevealCardPublicly(chosen)` 与 `ReturnCardToDeck(chosen, toTop:true)` 写在同一段里
        /// ——客户端消费 `RevealLog`（展示提示条）时，权威模型已经把那牌放到牌库顶了，
        /// 于是"展示"这一步在玩家眼里从来没发生过（用户反馈：看不到被随机选中的是哪张）。
        ///
        /// 现在的时序（与 `FlushInspectBatchOnlineAsync` 同款"确认后才继续结算"）：
        ///  ① **展示阶段**：`RevealCardPublicly` 登记公开信息（`GameSnapshot.RevealLog`，两端都能看到这张原手牌），
        ///     牌**不动**（仍在手牌，权威区与两端呈现一致）；
        ///  ② **展示结束回执**：向"看的一方"（来源控制者）下一次 `Kind.InspectCards`，等其确认；
        ///     `ForceChoice = true` ⇒ 客户端不给取消出口（"已经不能取消，只有卡文写『可以』才能取消"）；
        ///  ③ **回执之后**才移动，并接续卡文后续动作（预测2 / 可选洗牌由动作链自己继续）。
        ///
        /// 幂等：随机**只掷一次**（选中 UID 在本段锁定），移动在 await 之后只做一次；
        /// 重复/迟到的回包由网关按请求 id 收敛，进不到这里；展示期间那张牌若已被别的效果移走，
        /// 就不再移动（记未做成），绝不"按旧选中 UID 硬造一次移动"。
        /// </summary>
        private async System.Threading.Tasks.Task ResolveRevealThenPutOnTopAsync(EffectAction action, CardInstance source)
        {
            var players = ResolvePlayerSide(source, ArgAt(action, 0, "目标玩家"));
            foreach (int player in players)
            {
                var hand = ZoneManagerRef?.GetZoneCards(CardZone.Hand, player);
                if (hand == null || hand.Count == 0) continue;
                var chosen = hand[CovertShuffleRng.Next(hand.Count)];
                string chosenUid = chosen.UID;

                // ① 展示阶段（公开信息；牌不动）
                RevealCardPublicly(chosen, player);

                // ② 展示结束回执（只有"看得见但本来看不到"的一方才需要开窗：
                //    目标玩家自己的手牌不需要征求自己的确认，也不该让对手白看一次）
                if (HasGateway)
                {
                    int viewer = source != null ? source.EffectiveControllerId : -1;
                    if (viewer > 0 && viewer != player)
                        await ShowRevealedHandCardOnlineAsync(viewer, chosen, player);
                }

                // ③ 展示完成 → 才移动
                var live = ZoneManagerRef?.GetZoneCards(CardZone.Hand, player)
                    ?.Find(c => c != null && string.Equals(c.UID, chosenUid, StringComparison.Ordinal));
                if (live == null || live.CurrentZone != CardZone.Hand)
                {
                    Godot.GD.PrintErr($"[EffectEngine] ⛔ RandomHandDisposition：展示期间 {chosenUid} 已离开手牌 → 不再移动");
                    MarkActionIneffective("RandomHandDisposition", "展示期间该牌已离开手牌");
                    continue;
                }
                TurnManagerRef.ReturnCardToDeck(live, live.OwnerId, toTop: true);
                RecordActionOutcome(ActionVerb.RandomHandDisposition, 1, live);
            }
        }

        /// <summary>【JZ067】把"刚被展示的那张手牌"下发给看的一方并等其确认（回执，不改任何状态）。</summary>
        private async System.Threading.Tasks.Task ShowRevealedHandCardOnlineAsync(int viewer, CardInstance card, int owner)
        {
            if (card == null) return;
            var req = new Script.Net.ChoiceRequest
            {
                PlayerId = viewer,
                RequestKind = Script.Net.ChoiceRequest.Kind.InspectCards,
                Prompt = $"公开展示：玩家{owner} 的手牌「{card.PlayerTemplate?.CardName ?? card.UID}」",
                // "展示"是已经发生的事实，不是"要不要看"的选择 ⇒ 客户端不提供取消出口
                ForceChoice = true,
            };
            req.OptionUids.Add(card.UID);
            // 引用按**拥有者**投影：这是公开信息，展示期间不该被手牌隐藏规则挡住
            req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, card.CurrentZone, card.OwnerId));
            try
            {
                var res = await AskAsync(viewer, req);
                if (res == null || res.Cancelled)
                    Godot.GD.Print($"[EffectEngine] 展示（联机）：玩家{viewer} 未确认/超时（不影响后续结算）");
            }
            catch (System.Exception ex)
            {
                Godot.GD.PrintErr($"[EffectEngine] ⚠ 展示（联机）请求异常：{ex.GetType().Name}: {ex.Message}（不影响后续结算）");
            }
        }

        private void ResolveRandomLowestCost(EffectAction action, CardInstance source, string eventArea)
        {
            string area = !string.IsNullOrEmpty(eventArea) ? eventArea : source?.ZoneDetailId;
            if (source == null || string.IsNullOrEmpty(area) || ZoneManagerRef == null) return;
            int controller = AttributionController(source);
            var pool = ZoneManagerRef.GetAllCardsInAreaIncludingAttached(area)
                .Where(c => CardManager.IsFaceUpAreaCharacter(c) && !c.IsDying
                    && c.EffectiveControllerId != controller).ToList();
            if (pool.Count == 0) return;
            int least = pool.Min(c => c.PlayerTemplate.Cost);
            pool = pool.Where(c => c.PlayerTemplate.Cost == least).ToList();
            var chosen = pool[CovertShuffleRng.Next(pool.Count)];
            CM.DestroyInstance(chosen, controller);
            RecordActionOutcome(ActionVerb.RandomDestroyLowestCost, 1, chosen);
        }

        private async System.Threading.Tasks.Task DestroyLowestCostCharacterAsync(CardInstance source, string eventArea)
        {
            string area = !string.IsNullOrEmpty(eventArea) ? eventArea : source?.ZoneDetailId;
            if (source == null || string.IsNullOrEmpty(area) || ZoneManagerRef == null) return;
            var pool = LowestCostCharacters(area);
            if (pool.Count == 0) return;
            int player = AttributionController(source);
            var selected = pool[0];
            if (pool.Count > 1 && HasGateway)
            {
                var versions = pool.ToDictionary(c => c.UID, c => c.VersionId);
                var reply = await AskAsync(player, new Script.Net.ChoiceRequest
                {
                    PlayerId = player, SourceUid = source.UID,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                    Prompt = "从并列最低印刷费用的角色中选择一个消灭",
                    ForceChoice = true, OptionUids = pool.Select(c => c.UID).ToList(),
                });
                var current = LowestCostCharacters(area)
                    .Where(c => versions.TryGetValue(c.UID, out int version) && version == c.VersionId).ToList();
                selected = current.Find(c => reply != null && !reply.Cancelled && c.UID == reply.SelectedUid)
                    ?? current.FirstOrDefault();
            }
            if (selected != null && CM.ResolveDeath(selected, CardManager.DeathCause.Destroy, causePlayerId: player))
                RecordActionOutcome(ActionVerb.DestroyLowestCostCharacter, 1, selected);
        }

        private List<CardInstance> LowestCostCharacters(string area)
        {
            var characters = ZoneManagerRef.GetZoneCards(CardZone.AreaZone, 0, area)
                .Where(c => c?.PlayerTemplate != null && !c.IsCovert && !c.IsDying && !c.IsAttached
                    && (c.EffectiveCategoryFlag & CardCategory.Character) != 0).ToList();
            if (characters.Count == 0) return characters;
            int minimum = characters.Min(c => c.PlayerTemplate.Cost);
            return characters.FindAll(c => c.PlayerTemplate.Cost == minimum);
        }

        private void ResolveSacrificeAndReturnGroup(EffectAction action, CardInstance source)
        {
            if (source == null || ZoneManagerRef == null) return;
            var cards = ZoneManagerRef.GetZoneCards(CardZone.AreaZone, source.EffectiveControllerId)
                .Where(c => c != null && !c.IsCovert && !c.IsDying && (c.EffectiveCategoryFlag & CardCategory.Character) != 0
                    && DeckSearchFilter.Matches(ArgAt(action, 0, ""), c))
                .Select(c => (Card: c, Area: c.ZoneDetailId)).ToList();
            // 先完成整批牺牲，再逐个回场；不把中途新进场的卡加入本批。
            var returnable = new List<(CardInstance Card, string Area, int Version)>();
            int sacrificed = 0;
            var batchCards = cards.Select(entry => entry.Card).ToHashSet();
            void RecordMove(CardInstance card, CardZone zone, int seat, string areaUid)
            {
                if (batchCards.Contains(card))
                    TurnManagerRef?.RecordPublicZoneMove(card, zone, seat, areaUid);
            }

            ZoneManagerRef.OnCardMoved += RecordMove;
            try
            {
                foreach (var entry in cards)
                {
                    if (!CardManager.IsFaceUpAreaCharacter(entry.Card) || entry.Card.IsDying
                        || !CM.ResolveDeath(entry.Card, CardManager.DeathCause.Sacrifice)) continue;
                    sacrificed++;
                    if (entry.Card.CurrentZone.IsGraveyardLike())
                        returnable.Add((entry.Card, entry.Area, entry.Card.VersionId));
                }
                // 「然后」只在整个牺牲集合完成时继续；合法去向替代与指示物消失仍算牺牲成功。
                RecordActionOutcome(ActionVerb.SacrificeAndReturnGroup, sacrificed, null, expected: cards.Count);
                if (sacrificed < cards.Count) return;
                foreach (var entry in returnable)
                    if (entry.Card.CurrentZone.IsGraveyardLike() && entry.Card.VersionId == entry.Version
                        && TurnManagerRef.AreaManagerRef.GetAreaInstance(entry.Area) != null)
                        ZoneManagerRef.MoveToArea(entry.Card, entry.Area, entry.Card.OwnerId);
            }
            finally { ZoneManagerRef.OnCardMoved -= RecordMove; }
        }

        private void ResolveTransferIcons(EffectAction action, CardInstance source, CardInstance target)
        {
            if (source == null || target == null || !IsOnField(target)
                || !IconCountRule.TryParseIconList(ArgAt(action, 0, ""), out var icons, out _)) return;
            if (ReferenceEquals(source, target) && IsSourceVersionCurrent(source)) return;
            bool sourceCanReceive = IsOnField(source) && !source.IsCovert && IsSourceVersionCurrent(source);
            var values = icons.Select(icon => (Attribute: IconToAttribute(icon), Count: IconCountRule.CountOnCard(target, icon)))
                .ToArray();
            foreach (var (attribute, count) in values)
            {
                RegisterTimedMod(new TimedMod { Kind = "IconLoss", TargetUid = target.UID, Value = attribute,
                    ResetSerial = target.StateResetSerial, ExpireTurn = CurrentTurn });
                if (sourceCanReceive && count > 0)
                {
                    source.Grant("Attribute", attribute, count);
                    RegisterTimedMod(new TimedMod { Kind = "TransferredIcon", TargetUid = source.UID, Value = attribute,
                        Amount = count, ResetSerial = source.StateResetSerial, ExpireTurn = CurrentTurn });
                }
            }
            ReapplyIconSuppressions();
            UiNotificationBus.Instance?.NotifyVisualDirty();
        }

        private void ResolveAreaPowerPlacement(EffectAction action, CardInstance source)
        {
            var areas = TurnManagerRef?.AreaManagerRef;
            if (source == null || areas == null) return;
            string filter = ArgAt(action, 0, "");
            foreach (string area in areas.GetOrderedAreaUids().ToArray())
            {
                bool eligible = filter == "已毁灭" ? areas.IsAreaDestroyed(area)
                    : filter.Length > 0 && ZoneManagerRef.GetZoneCards(CardZone.AreaZone, source.EffectiveControllerId, area)
                        .Any(c => c != null && !c.IsDying && !c.IsCovert && (c.EffectiveCategoryFlag & CardCategory.Character) != 0
                            && DeckSearchFilter.Matches(filter, c));
                if (eligible) areas.AddPowerMark(area, source.EffectiveControllerId, 1);
            }
        }

        private EffectAction SearchFrom(EffectAction action, string scope)
        {
            var copy = CloneActionWithoutOptional(action);
            copy.Optional = action.Optional;
            while (copy.Args.Count < 4) copy.Args.Add("");
            copy.Args[3] = scope;
            return copy;
        }

        private void ResolveUnionSearchSync(EffectAction action, CardInstance source, CardInstance target, string area)
        {
            // 强制选择而无网关时，与既有 Search 一致使用确定性第一项；不同时私看两个区域。
            ResolveSearch(SearchFrom(action, IsOwnDeckSearchBlocked() ? "墓地" : "牌库"), source, target, area);
        }

        private sealed class ControlEffect
        {
            public CardInstance Source;
            public CardInstance Target;
            public int PreviousController;
            public int Controller;
            public int TargetResetSerial;
            public string SubCategory;
            public bool EndOnTargetFlip;
            public bool IsContinuous;
            public int? ExpireTurn;
        }

        private readonly List<ControlEffect> _controlEffects = new();

        private void ApplyControlEffect(CardInstance target, int controller, CardInstance source = null,
            string subCategory = "", bool endOnTargetFlip = false, int? expireTurn = null, bool isContinuous = false)
        {
            if (source != null && (!IsOnField(source) || !IsOnField(target))) return;
            _controlEffects.Add(new ControlEffect
            {
                Source = source, Target = target, Controller = controller,
                PreviousController = isContinuous && !_controlEffects.Any(item => item.Target == target)
                    ? target.OwnerId : target.ControllerId,
                TargetResetSerial = target.StateResetSerial, SubCategory = subCategory,
                EndOnTargetFlip = endOnTargetFlip, ExpireTurn = expireTurn, IsContinuous = isContinuous,
            });
            if (!string.IsNullOrEmpty(subCategory)) target.Grant("SubCategory", subCategory, 1);
            ZoneManagerRef?.ChangeController(target, controller);
            ReevaluatePrereqs(controller);
            ReevaluateAuras(controller);
            UiNotificationBus.Instance?.NotifyVisualDirty();
        }

        public void ClearControlEffectsAfterMove(CardInstance moved)
        {
            if (_controlEffects.Count == 0 || IsOnField(moved)) return;
            _controlEffects.RemoveAll(effect => effect.Target == moved);
            ExpireControlEffects(effect => effect.Source == moved);
        }

        public void ClearControlEffectsAfterFlip(CardInstance flipped)
        {
            if (flipped == null) return;
            // A13：来源翻背视作离场。JZ027 也在目标翻背时结束。
            ExpireControlEffects(effect => effect.Source == flipped || (effect.EndOnTargetFlip && effect.Target == flipped));
        }

        private void ExpireControlEffects(Func<ControlEffect, bool> expires)
        {
            foreach (var effect in _controlEffects.Where(expires).ToArray())
            {
                int index = _controlEffects.IndexOf(effect);
                if (index < 0) continue;
                var target = effect.Target;
                var successor = _controlEffects.Skip(index + 1).FirstOrDefault(item => item.Target == target);
                _controlEffects.RemoveAt(index);
                if (!IsOnField(target)) continue;

                if (!string.IsNullOrEmpty(effect.SubCategory) && target.StateResetSerial == effect.TargetResetSerial
                    && !_controlEffects.Any(item => item.Target == target
                    && item.TargetResetSerial == effect.TargetResetSerial && item.SubCategory == effect.SubCategory))
                    target.Revoke("SubCategory", effect.SubCategory, 1);

                // 后续控制效果结算后仍然生效，其到期时跳过这次已经结束的夺控。
                if (successor != null)
                {
                    if (successor.PreviousController == effect.Controller)
                        successor.PreviousController = effect.PreviousController;
                }
                else if (target.ControllerId == effect.Controller && ZoneManagerRef?.IsInCommittedFieldBucket(target) == true)
                {
                    // 已被摘出旧区的宿主会随实际换区一次设定操控者，不在半途中广播原地换边。
                    // 按层撤销：仍在期限内的临时／来源型夺控不能被初拥提前撤销。
                    // 只有多张初拥而没有其它夺控时，保留已有 FAQ 的归还拥有者口径。
                    int fallback = effect.PreviousController;
                    if (effect.IsContinuous)
                    {
                        bool hasOtherControl = _controlEffects.Any(item => item.Target == target && !item.IsContinuous);
                        fallback = hasOtherControl
                            ? _controlEffects.Last(item => item.Target == target).Controller : target.OwnerId;
                    }
                    ZoneManagerRef?.ChangeController(target, fallback);
                }

                ReevaluateAuras(target.ControllerId);
                UiNotificationBus.Instance?.NotifyVisualDirty();
            }
        }

        private async Task ResolveUnionSearchAsync(EffectAction action, CardInstance source, CardInstance target, string area)
        {
            if (source == null || !HasGateway) return;
            string sourceAreaAtTrigger = _currentSourceAreaAtTrigger;
            int player = EffectController(source);
            if (player <= 0 || TurnManagerRef == null) return;
            var scope = new ChoiceRequest { PlayerId = player, SourceUid = source.UID,
                RequestKind = ChoiceRequest.Kind.ForceChoice, ForceChoice = true, Prompt = "选择检索区域" };
            if (!IsOwnDeckSearchBlocked())
            {
                scope.OptionUids.Add("牌库");
                scope.OptionLabels.Add("牌库（寻找后洗牌）");
            }
            scope.OptionUids.Add("墓地"); scope.OptionLabels.Add("墓地");
            var selectedScope = await AskAsync(player, scope);
            string chosenScope = selectedScope?.SelectedUid;
            if (chosenScope == null || !scope.OptionUids.Contains(chosenScope)) return;
            var scoped = SearchFrom(action, chosenScope);
            if (IsDeckOnlySearchBlocked(scoped)) return;
            var candidates = CollectSearchMatches(scoped, player, source);
            if (candidates.Count > 0)
            {
                var req = new ChoiceRequest { PlayerId = player, SourceUid = source.UID,
                    RequestKind = ChoiceRequest.Kind.SelectDeckCard, ForceChoice = true, Prompt = "选择检索的牌" };
                foreach (var card in candidates)
                { req.OptionUids.Add(card.UID); req.OptionLabels.Add(card.PlayerTemplate.CardName);
                  req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, card.CurrentZone, card.OwnerId)); }
                var result = await AskAsync(player, req);
                var picked = candidates.FirstOrDefault(c => c.UID == result?.SelectedUid);
                if (picked == null) { if (chosenScope == "牌库") TurnManagerRef.ShuffleDeckOf(player); return; }
                if (chosenScope == "牌库") TurnManagerRef.RemoveCardFromDeckOf(player, picked);
                ApplySearchDestination(picked, ArgAt(action, 1, "手牌"), ArgAt(action, 2, ""), source, target, area,
                    sourceAreaAtTrigger);
            }
            if (chosenScope == "牌库") TurnManagerRef.ShuffleDeckOf(player);
        }
    }
}
