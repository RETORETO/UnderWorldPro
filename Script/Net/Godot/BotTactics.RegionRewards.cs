using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal readonly record struct RecoveryHand(int Current, int Projected, int Limit);
        private readonly Dictionary<int, RecoveryHand> _recoveryHands = new();

        internal RecoveryHand EndHandForecast(int seat)
        {
            if (_recoveryHands.TryGetValue(seat, out var cached)) return cached;
            var player = _snapshot?.Players?.Find(p => p?.PlayerId == seat);
            var hand = _cards.Where(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == seat).ToList();
            int projected = hand.Count;
            int deck = DeckSize(seat);
            int limit = Math.Max(0, player?.HandLimit ?? 7);
            bool drawsBlocked = DrawBlocked(seat);
            foreach (var entry in _stack.Reverse())
            {
                if (entry.FaceDown || ProjectedStack.Skipped.Contains(entry)) continue;
                int draw = drawsBlocked ? 0 : seat == 1 ? entry.P1PendingDraw : entry.P2PendingDraw;
                int take = seat == 1 ? entry.P1PendingTake : entry.P2PendingTake;
                int discard = seat == 1 ? entry.P1PendingDiscard : entry.P2PendingDiscard;
                int gain = Math.Min(deck, draw + take);
                deck -= gain;
                projected = Math.Max(0, projected + gain - discard);
            }

            var action = _snapshot?.FirstPlayerId == seat ? ActionFirst : ActionSecond;
            if (seat == _seat && player != null && _phase <= action)
            {
                int mana = player.AvailableMana;
                if (player.EstablishAssetCount > 0 && hand.FirstOrDefault(card => Template(card) is { } template &&
                    (card.PrintedEffectsSuppressed || !HasGraveDuelPayoff(template)) &&
                    !template.HasUnconditionalInherentKeyword("非资产") &&
                    card.GrantedKeywords?.Contains("非资产") != true) is { } asset)
                {
                    hand.Remove(asset);
                    projected--;
                    mana++;
                }
                if (player.DeployCovertCount > 0 && !player.DeployCovertBlocked && mana > 1 &&
                    (_snapshot?.AreaCards ?? new()).Any(area => area?.Uid != null && Pending(area.Uid, CombatType.Power)) &&
                    hand.FirstOrDefault(source => Template(source) is { } card &&
                        card.CategoryFlag == CardCategory.Character && card.Cost >= 0 && card.Cost < mana &&
                        !card.HasUnconditionalInherentKeyword("公开") && source.GrantedKeywords?.Contains("公开") != true &&
                        card.EffectDataList?.Any(effect => effect?.Timing == EffectTiming.UncoverTrigger) == true &&
                        MeetsLoyalty(card)) is { } covert)
                {
                    hand.Remove(covert);
                    projected--;
                    mana--;
                }
                if (_snapshot?.AreaCards?.Any(area => area?.Uid != null &&
                    !_stack.Any(entry => entry.WonAreaUid == area.Uid)) == true)
                {
                    var choices = hand.Select(source => (Source: source, Card: Template(source)))
                        .Where(item => item.Card is { Cost: >= 0 } &&
                            item.Card.CategoryFlag is CardCategory.Character or CardCategory.Sorcery &&
                            !item.Card.CannotBePlayedNormally && !item.Card.PlayFromGraveyardOnly && !DoomBlocks(item.Card) &&
                            (string.IsNullOrEmpty(item.Card.UniqueField) || !_cards.Any(other =>
                                other.ControllerId == seat && Character(other) && Template(other)?.UniqueField == item.Card.UniqueField)) &&
                            MeetsLoyalty(item.Card, seat))
                        .Select(item => (item.Source, item.Card, Payment: ForecastHandPayment(item.Source, item.Card, seat),
                            Income: GuaranteedRefill(item.Card, drawsBlocked) + CastDrawIncome(item.Card, item.Source.Uid, seat)))
                        .Where(item => item.Payment.Discounts != null &&
                            (item.Card.CategoryFlag == CardCategory.Character || !SorceryLocked &&
                                (item.Income > 0 || BotPlayProfile.Describe(item.Card)?.RequiresTarget == true &&
                                 IsUsefulSpell(item.Card, int.MaxValue, Math.Max(0, item.Payment.Cost)) && HasUsefulSpellTarget(item.Source.Uid, item.Card))))
                        .OrderBy(item => item.Payment.Cost).ToList();
                    var usedDiscounts = new HashSet<CostModSnap>();
                    var deployed = new HashSet<string>();
                    // 安全余量已预留堆叠与调查的消耗。仅对后续主动出牌共用这份余量。
                    int optionalBudget = Math.Min(deck, LibraryBudget());
                    for (int i = 0; i < 3; i++)
                    {
                        int Cost((int Cost, CostModSnap[] Discounts) payment) =>
                            Math.Max(0, payment.Cost + payment.Discounts.Where(usedDiscounts.Contains).Sum(mod => mod.Amount));
                        var next = choices.Where(item => !deployed.Contains(string.IsNullOrEmpty(item.Card.UniqueField) ? item.Source.Uid : item.Card.UniqueField))
                            .OrderBy(item => Cost(item.Payment)).FirstOrDefault();
                        if (next.Source == null || Cost(next.Payment) > mana) break;
                        deployed.Add(string.IsNullOrEmpty(next.Card.UniqueField) ? next.Source.Uid : next.Card.UniqueField);
                        mana -= Cost(next.Payment);
                        usedDiscounts.UnionWith(next.Payment.Discounts);
                        int income = Math.Min(optionalBudget, next.Income);
                        projected += income - 1;
                        optionalBudget -= income;
                        deck -= income;
                    }
                }
            }

            if (!drawsBlocked)
                projected += Math.Min(deck, (_snapshot?.AreaCards ?? new()).Count(area => area?.Uid != null &&
                    !_stack.Any(entry => entry.WonAreaUid == area.Uid && !ProjectedStack.Skipped.Contains(entry)) &&
                    Pending(area.Uid, CombatType.Investigation) && InvestigationAfterStack(area.Uid, seat) > 0));
            return _recoveryHands[seat] = new RecoveryHand(
                _cards.Count(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == seat), Math.Max(0, projected), limit);
        }

        private int InvestigationAfterStack(string area, int seat)
        {
            int current = Total(area, seat, CombatType.Investigation) - Total(area, 3 - seat, CombatType.Investigation);
            if (_stack.Length == 0) return current;
            foreach (var state in ProjectedStack.Cards.Values.Where(row => row.Card.ZoneDetailId == area &&
                row.Card.Zone is CardZone.AreaZone or CardZone.AttachedZone && row.Card.ControllerId is 1 or 2))
            {
                int icons = Stat(state.Card, CombatType.Investigation);
                int before = state.Entered || state.Card.IsTapped ? 0 : icons;
                int after = state.Departure != null || state.Tapped || state.TextSuppressed ? 0 : icons +
                    ConditionalStackDelta(state, ProjectedStack, "调查") +
                    (state.Card.ControllerId == _snapshot.FirstPlayerId
                        ? ConditionalStackDelta(state, ProjectedStack, "先手调查") : 0);
                current += (state.Card.ControllerId == seat ? 1 : -1) * (after - before);
            }
            return current;
        }

        private (int Cost, CostModSnap[] Discounts) ForecastHandPayment(ZoneCardRef source, PlayerCardData card, int seat)
        {
            var projected = _snapshot.View?.PlayTargets?.Find(row => row.SourceUid == source.Uid);
            var profile = BotPlayProfile.Describe(card);
            if (projected?.NormalPlayBlocked == true || profile is { RequiresTarget: true, AreaOnly: false, ServerDriven: false } && projected?.TargetUids?.Count is not > 0)
                return (-1, null);
            if (card.ExtraCost != null)
            {
                if (projected?.TargetCosts?.Count is not > 0) return (-1, null);
                return (projected.TargetCosts.Values.Min(), Array.Empty<CostModSnap>());
            }
            var instance = new CardInstance(card, source.Uid) { OwnerId = seat, ControllerId = seat, CurrentZone = CardZone.Hand };
            var mods = (_snapshot.CostMods ?? new()).Where(mod => mod?.PlayerId == seat &&
                string.IsNullOrEmpty(mod.AttachmentHostFilter) &&
                (string.IsNullOrEmpty(mod.AffectedCardUid) || mod.AffectedCardUid == source.Uid) &&
                CostModFilter.Matches(mod.FilterText, instance, card.CardName, card.Organization)).ToArray();
            return (card.Cost - mods.Sum(mod => mod.Amount), mods.Where(mod => mod.ConsumeOnce).ToArray());
        }

        private int CastDrawIncome(PlayerCardData card, string uid, int seat)
        {
            if (card == null || DrawBlocked(seat)) return 0;
            var cast = new CardInstance(card, uid) { OwnerId = seat, ControllerId = seat, CurrentZone = CardZone.Hand };
            return ProjectedStack.Cards.Values.Where(source => source.Card.ControllerId == seat &&
                    source.Card.Uid != uid && GrantSourceActive(source) &&
                    source.Card.Zone is CardZone.AreaZone or CardZone.AttachedZone)
                .SelectMany(source => Template(source.Card)?.EffectDataList?.Where(effect =>
                    effect?.Timing == EffectTiming.OnCardPlayed && effect.EventCardRelation == "本方" &&
                    !effect.EventCardMustBeSelf && !effect.SameNameOncePerTurn &&
                    (effect.Scope == ZoneScope.AreaZone && source.Card.Zone == CardZone.AreaZone ||
                     effect.Scope == ZoneScope.AttachTarget && source.Card.Zone == CardZone.AttachedZone ||
                     effect.Scope == ZoneScope.Specified) &&
                    (effect.Condition?.Predicate is null or "" or "Always" ||
                     effect.Condition.Predicate == "PlayedSorcery" && card.CategoryFlag.HasFlag(CardCategory.Sorcery)) &&
                    (string.IsNullOrEmpty(effect.EventCardFilter) || DeckSearchFilter.Matches(effect.EventCardFilter, cast)))
                    ?? Enumerable.Empty<EffectData>())
                .Sum(effect => RefillOf(effect, false));
        }

        private static int GuaranteedRefill(PlayerCardData card, bool drawsBlocked) =>
            card.EffectDataList?.Where(effect => effect != null &&
                    (effect.Timing == EffectTiming.OnSorceryCast || effect.Timing == EffectTiming.EnterTrigger && effect.Forced) &&
                    effect.Condition?.Predicate is null or "" or "Always")
                .Sum(effect => RefillOf(effect, drawsBlocked)) ?? 0;

        private static int RefillOf(EffectData effect, bool drawsBlocked) =>
            effect.HasModes || effect.OptionalPayCost > 0 ? 0 : effect.Actions
                .Where(action => action is
                    { Verb: ActionVerb.Draw or ActionVerb.DrawFromBottom, Optional: false, ThenDependent: false, PauseForConfirm: false } &&
                    string.IsNullOrEmpty(action.RequirePredicate) && string.IsNullOrEmpty(action.PerTargetValueExpr) &&
                    (!drawsBlocked || !CountsAsDraw(action)) &&
                    (action.Verb == ActionVerb.DrawFromBottom || action.Args?.ElementAtOrDefault(1) is null or "" or "自己" or "双方" or "每位玩家"))
                .Sum(action => WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int count) ? Math.Clamp(count, 0, 30) : 0);

        internal double RegionReward(IEnumerable<EffectAction> actions, int cost = 0)
        {
            var hand = new[] { EndHandForecast(_seat), EndHandForecast(3 - _seat) };
            int[] actual = hand.Select(item => item.Current).ToArray();
            int[] projected = hand.Select(item => item.Projected).ToArray();
            int[] stock = { DeckSize(_seat), DeckSize(3 - _seat) };
            bool authoritativeCount = _snapshot?.View?.ViewerPlayerId == _seat;
            int allowance = LibraryBudget();
            double value = -cost * 3;
            foreach (var action in actions ?? Enumerable.Empty<EffectAction>())
            {
                if (action == null) continue;
                bool draw = action.Verb is ActionVerb.Draw or ActionVerb.DrawTo or ActionVerb.DrawFromBottom;
                bool discard = action.Verb == ActionVerb.Discard;
                bool search = action.Verb == ActionVerb.Search && action.Args?.ElementAtOrDefault(1) is "手牌" or "加入手牌";
                if (!draw && !discard && !search) { value += 3; continue; }
                if (discard && !Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out _)) continue;
                string side = search ? action.Args?.ElementAtOrDefault(4) : action.Args?.ElementAtOrDefault(1);
                int first = _snapshot?.FirstPlayerId == 3 - _seat ? 1 : 0;
                int[] recipients = side switch
                {
                    "每位玩家" or "双方" => new[] { first, 1 - first },
                    "对手" => new[] { 1 },
                    "先手玩家" or "先手" => new[] { first },
                    "后手玩家" or "后手" => new[] { 1 - first },
                    _ => new[] { 0 },
                };
                int n = search ? 1 : Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int count)
                    ? Math.Clamp(count, 0, 30) : 1;
                int failures = 0;
                foreach (int sideIndex in recipients)
                {
                    int seat = sideIndex == 0 ? _seat : 3 - _seat;
                    if (search && sideIndex == 0 && action.Args?.ElementAtOrDefault(3) is null or "" or "牌库" &&
                        (_snapshot?.OwnDeckSearchBlocked == true ||
                        OwnLibraryTemplates() is { } known && !known.Any(card =>
                            DeckSearchFilter.Matches(action.Args?.FirstOrDefault(), new CardInstance(card, ""))))) continue;
                    bool library = draw || search;
                    bool countsAsDraw = draw && CountsAsDraw(action);
                    if (countsAsDraw && DrawBlocked(seat)) continue;
                    int amount = action.Verb == ActionVerb.DrawTo ? Math.Max(0, n - actual[sideIndex]) : n;
                    if (discard) amount = -Math.Min(amount, actual[sideIndex]);
                    if (authoritativeCount && countsAsDraw && amount > stock[sideIndex])
                        failures |= 1 << sideIndex;
                    if (library && authoritativeCount) amount = Math.Min(amount, stock[sideIndex]);
                    if (library)
                    {
                        stock[sideIndex] = Math.Max(0, stock[sideIndex] - amount);
                        if (sideIndex == 0 && amount > allowance) value -= countsAsDraw ? 30 : 10;
                        if (sideIndex == 0) allowance -= amount;
                    }
                    for (int i = 0; i < Math.Abs(amount); i++)
                    {
                        int size = Math.Max(0, projected[sideIndex] + (amount > 0 ? i + 1 : -i));
                        double marginal = size == 0 ? 0.25 : size <= 2 ? 9 :
                            size <= 4 ? 6 : size <= hand[sideIndex].Limit ? 3 : 0.25;
                        value += Math.Sign(amount) * marginal * (sideIndex == 0 ? 1 : -0.95);
                    }
                    actual[sideIndex] += amount;
                    projected[sideIndex] = Math.Max(0, projected[sideIndex] + amount);
                }
                if (failures != 0) return RegionDrawResult(failures);
            }
            return value;
        }

        private double RegionDrawResult(int failures)
        {
            var own = _snapshot?.Players?.Find(player => player?.PlayerId == _seat);
            var enemy = _snapshot?.Players?.Find(player => player?.PlayerId == 3 - _seat);
            int ownScore = own?.ScoreTotal ?? 0;
            int enemyScore = enemy?.ScoreTotal ?? 0;
            bool ownThreshold = own != null && ownScore >= own.VictoryThreshold;
            bool enemyThreshold = enemy != null && enemyScore >= enemy.VictoryThreshold;
            if (ownThreshold != enemyThreshold) return ownThreshold ? 1000 : -1000;
            if (ownThreshold && ownScore != enemyScore || failures == 3)
                return 1000 * ownScore.CompareTo(enemyScore);
            return failures == 1 ? -1000 : 1000;
        }
    }
}
