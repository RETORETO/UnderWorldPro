using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using Script.Manager;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal static IReadOnlyDictionary<string, int> ReadOwnLibrary(GameInitializer game, GameSnapshot view, int seat)
        {
            var turn = game?.TurnManager;
            if (turn == null || view == null || seat is not (1 or 2) || turn.TurnCount != view.TurnCount ||
                (int)turn.CurrentPhase != view.CurrentPhase || turn.PriorityPlayerId != view.PriorityPlayerId) return null;
            var deck = game.ZoneManager.GetZoneCards(CardZone.Deck, seat);
            // Keep the inventory in template order without exposing the order of the deck.
            var ids = new string[deck.Count];
            int count = 0;
            foreach (var card in deck)
                if (card.PlayerTemplate?.UID is string uid) ids[count++] = uid;
            Array.Sort(ids, 0, count, StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(count, StringComparer.Ordinal);
            for (int i = 0; i < count;)
            {
                int start = i++;
                while (i < count && ids[i] == ids[start]) i++;
                counts.Add(ids[start], i - start);
            }
            return counts;
        }

        private int? OwnLibraryCount(string code) => _ownLibrary?.Where(row => row.Key.StartsWith(code + "_", StringComparison.Ordinal))
            .Sum(row => row.Value) ?? _opponent?.OwnDeck.Count(card => card.Card?.UID?.StartsWith(code + "_", StringComparison.Ordinal) == true);

        private IEnumerable<PlayerCardData> OwnLibraryTemplates() => _ownLibrary?.Keys.Select(uid =>
            CardTemplateLookup.ResolveByUid(uid)).OfType<PlayerCardData>() ?? _opponent?.OwnDeck.Select(card => card.Card);

        internal readonly record struct LibraryEstimate(double ExpectedValue, double HitChance);

        internal LibraryEstimate? EstimateLibrary(int seat, IEnumerable<int> positions,
            Func<PlayerCardData, double> value, Func<PlayerCardData, bool> wanted,
            bool canArrange = false, bool afterShuffle = false)
        {
            var known = seat == _seat ? _opponent?.OwnDeck : _opponent?.OpponentDeck;
            // The inventory is a multiset. Position-less entries carry no ordering information.
            var stock = known?.Where(c => c.Card != null).ToArray();
            if (stock is not { Length: > 0 } && seat == _seat && _ownLibrary != null)
                stock = _ownLibrary.SelectMany(item => Enumerable.Repeat(CardTemplateLookup.ResolveByUid(item.Key) as PlayerCardData,
                        Math.Max(0, item.Value))).OfType<PlayerCardData>()
                    .Select(card => new BotKnownCard(card, CardZone.Deck, null, card.Cost, null)).ToArray();
            if (stock is not { Length: > 0 }) return null;
            int size = Math.Max(DeckSize(seat), stock.Length);
            var slots = positions.Where(slot => slot >= 0 && slot < size).Distinct().ToArray();
            if (slots.Length == 0) return default(LibraryEstimate);
            var fixedCards = afterShuffle ? Array.Empty<BotKnownCard>() : stock.Where(c => c.Position.HasValue).ToArray();
            var inWindow = fixedCards.Where(c => slots.Contains(c.Position.Value)).ToArray();
            var candidates = (afterShuffle ? stock : stock.Where(c => !c.Position.HasValue)).Select(c => c.Card).ToArray();
            int unknown = slots.Length - inWindow.Length;
            double expectedValue = inWindow.Sum(c => value(c.Card));
            bool fixedHit = inWindow.Any(c => wanted(c.Card));
            if (unknown <= 0) return new LibraryEstimate(expectedValue, fixedHit ? 1 : 0);
            if (canArrange && !afterShuffle && seat == _seat && _opponent?.ControlsOwnLibrary == true && candidates.Length >= unknown)
            {
                var selected = candidates.OrderByDescending(value).ThenBy(card => card.UID, StringComparer.Ordinal).Take(unknown).ToArray();
                return new LibraryEstimate(expectedValue + selected.Sum(value), fixedHit || selected.Any(wanted) ? 1 : 0);
            }
            // Extra slots with no inventory information provide no evidence of a hit.
            int pool = Math.Max(candidates.Length, size - fixedCards.Length);
            if (pool == 0) return new LibraryEstimate(expectedValue, fixedHit ? 1 : 0);
            int draws = Math.Min(unknown, pool), hits = candidates.Count(wanted);
            double noHit = 1;
            for (int i = 0; i < draws; i++) noHit *= Math.Max(0, pool - hits - i) / (double)(pool - i);
            return new LibraryEstimate(expectedValue + candidates.Sum(value) * draws / pool, fixedHit ? 1 : 1 - noHit);
        }

        internal double DrawQuality(IEnumerable<int> slots, int mana, bool bottom = false, bool afterShuffle = false)
        {
            int size = DeckSize(_seat);
            if (size == 0) return 0;
            if (bottom) slots = slots.Select(offset => size - 1 - offset);
            bool Ready(PlayerCardData card) => card.Cost >= 0 && card.Cost <= mana && !card.CannotBePlayedNormally &&
                !card.PlayFromGraveyardOnly && MeetsLoyalty(card) &&
                (card.CategoryFlag.HasFlag(CardCategory.Character) || IsUsefulSpell(card, mana, card.Cost));
            double Value(PlayerCardData card) => Ready(card) ? 1.0 + Math.Min(1.5, (card.Power + card.Strength) * 0.2) : 0;
            var estimate = EstimateLibrary(_seat, slots, Value, Ready, canArrange: true, afterShuffle: afterShuffle);
            return estimate is { } result ? Math.Min(5, result.ExpectedValue + result.HitChance * 1.5) : 0;
        }

        internal double? SearchToHandValue(EffectAction action, int alreadyTaken = 0, bool afterShuffle = false)
        {
            if (action is not { Verb: ActionVerb.Search, ChooseSearchDestination: false, ThenDependent: false } ||
                !string.IsNullOrEmpty(action.RequirePredicate) || !string.IsNullOrEmpty(action.PerTargetValueExpr) ||
                action.Args?.ElementAtOrDefault(1) is not (null or "" or "手牌") ||
                action.Args?.ElementAtOrDefault(2) is not (null or "" or "展示") ||
                action.Args?.ElementAtOrDefault(4) is not (null or "" or "自己") ||
                !string.IsNullOrEmpty(action.Args?.ElementAtOrDefault(6))) return null;
            string scope = action.Args?.ElementAtOrDefault(3)?.Trim();
            bool fromGrave = scope is "墓地" or "本方墓地" or "己方墓地" or "自己墓地";
            int top = 0;
            if (!fromGrave && scope is not (null or "" or "牌库") &&
                (scope?.StartsWith("牌库顶:", StringComparison.Ordinal) != true ||
                    !WebSafeText.TryParseInt(scope["牌库顶:".Length..], out top) || top <= 0)) return null;
            if (!fromGrave && _snapshot?.OwnDeckSearchBlocked == true) return -3;
            if (!fromGrave && LibraryBudget() <= alreadyTaken) return -12;
            string filter = action.Args?.FirstOrDefault() ?? "";
            if (filter.Length > 0 && (!filter.StartsWith("类别:", StringComparison.Ordinal) &&
                    !filter.StartsWith("名称:", StringComparison.Ordinal) && !filter.StartsWith("子类别:", StringComparison.Ordinal) ||
                    filter.IndexOfAny(new[] { ',', '|', ';', '&', '，', '；', '$' }) >= 0)) return null;
            bool Matches(PlayerCardData card) => DeckSearchFilter.Matches(filter, new Script.Game.Entities.CardInstance(card, ""));
            if (top > 0)
            {
                var estimate = EstimateLibrary(_seat, Enumerable.Range(alreadyTaken,
                    Math.Min(top, Math.Max(0, DeckSize(_seat) - alreadyTaken))), card => Matches(card) ? 1 : 0,
                    Matches, canArrange: true, afterShuffle: afterShuffle);
                return estimate is { } result ? -3 + 9 * result.HitChance : null;
            }
            var available = fromGrave ? Grave(_seat).Select(Template).OfType<PlayerCardData>()
                : OwnLibraryTemplates();
            return available?.Where(Matches)
                .Select(card => 5 + (card.Cost >= 0 && card.Cost <= (_player?.AvailableMana ?? 0) &&
                    !card.CannotBePlayedNormally && !card.PlayFromGraveyardOnly && MeetsLoyalty(card) ? 2 : 0))
                .DefaultIfEmpty(-3).Max();
        }

        private static bool ReturnsToLibrary(ZoneCardRef card)
        {
            var template = Template(card);
            bool withdraws = card.GrantedKeywords?.Contains("撤回") == true ||
                !card.IsHidden && !card.IsCovert && !card.PrintedEffectsSuppressed &&
                template?.HasUnconditionalInherentKeyword("撤回") == true;
            return !withdraws && !TokenLifecycleRule.IsTokenTemplate(template) &&
                !TokenLifecycleRule.IsTokenTemplate(CardTemplateLookup.ResolveByUid(card.BaseTemplateUid) as PlayerCardData);
        }

        // An investigation can exhaust the deck before the influence contest in the same slot returns cards.
        internal int MandatoryLibraryMargin(int deck, ZoneCardRef changed = null, bool removed = false,
            ZoneCardRef tappedSource = null)
        {
            int margin = deck;
            bool blocked = DrawBlocked(_seat);
            if (_snapshot?.AreaCards == null) return deck - 1;
            var claimed = new HashSet<string>();
            int Returns(string area) => _field[area].Count(c => c.OwnerId == _seat &&
                (!removed || c != changed && c.AttachedToUid != changed?.Uid) && ReturnsToLibrary(c));

            for (int i = _stack.Length - 1; i >= 0; i--)
            {
                var entry = _stack[i];
                if (entry.OrderedLibraryAccess is { Count: > 0 } ordered)
                {
                    foreach (var access in ordered)
                    {
                        if (access.Seat != _seat) continue;
                        if (!access.CountsAsDraw) deck = Math.Max(0, deck - access.Count);
                        else if (!blocked) margin = Math.Min(margin, deck -= access.Count);
                        if (margin < 0) return margin;
                    }
                }
                else
                {
                    int draw = _seat == 1 ? entry.P1PendingDraw : entry.P2PendingDraw;
                    int take = _seat == 1 ? entry.P1PendingTake : entry.P2PendingTake;
                    if (take > 0) deck = Math.Max(0, deck - take);
                    if (draw > 0 && !blocked) margin = Math.Min(margin, deck -= draw);
                }
                if (string.IsNullOrEmpty(entry.WonAreaUid) || !claimed.Add(entry.WonAreaUid)) continue;
                int winner = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
                if (IsWinningClaim(entry.WonAreaUid, winner)) return margin;
                deck += Returns(entry.WonAreaUid);
            }

            foreach (var slot in _snapshot.AreaCards.Where(c => c?.Uid != null).OrderBy(c => AreaSlot(c.Uid)))
            {
                string area = slot.Uid;
                if (claimed.Contains(area)) continue;
                int ProjectedTotal(int seat, CombatType type)
                {
                    int total = Total(area, seat, type);
                    if (changed?.ZoneDetailId == area && changed.ControllerId == seat && !changed.IsTapped)
                        total -= Stat(changed, type);
                    if (tappedSource?.ZoneDetailId == area && tappedSource.ControllerId == seat && !tappedSource.IsTapped &&
                        tappedSource != changed) total -= Stat(tappedSource, type);
                    return total;
                }

                var (mine, enemy) = ClaimMarks(area);
                int Claimant(int a, int b) => Claimable(area, a, b) ? _seat : Claimable(area, b, a) ? 3 - _seat : 0;

                int winner = Claimant(mine, enemy);
                if (winner == 0 && !blocked && Pending(area, CombatType.Investigation) &&
                    ProjectedTotal(_seat, CombatType.Investigation) > ProjectedTotal(3 - _seat, CombatType.Investigation))
                    margin = Math.Min(margin, --deck);

                if (winner == 0 && Pending(area, CombatType.Power))
                {
                    int difference = ProjectedTotal(_seat, CombatType.Power) - ProjectedTotal(3 - _seat, CombatType.Power);
                    winner = Claimant(mine + Math.Max(0, difference), enemy + Math.Max(0, -difference));
                }
                if (winner == 0) continue;
                if (IsWinningClaim(area, winner)) return margin;
                deck += Returns(area);
            }

            return Math.Min(margin, deck - 1);
        }

        internal double InvestigationRelief(string targetUid, string sourceUid, EffectData effect)
        {
            if (effect?.Actions is not { Count: 1 } actions || actions[0]?.Verb is not
                (ActionVerb.Tap or ActionVerb.Destroy or ActionVerb.Bounce)) return 0;
            var target = Find(targetUid);
            if (target == null || target.ControllerId != _seat || target.IsTapped || !Character(target) ||
                !Pending(target.ZoneDetailId, CombatType.Investigation) || Stat(target, CombatType.Investigation) <= 0)
                return 0;
            if (actions[0].Verb == ActionVerb.Destroy && HasBattleImmunity(target)) return 0;
            int deck = DeckSize(_seat);
            if (deck > 4 || _snapshot?.View?.ViewerPlayerId != _seat) return 0;
            int before = MandatoryLibraryMargin(deck);
            if (before >= 0) return 0;
            int after = MandatoryLibraryMargin(deck, target, removed: actions[0].Verb != ActionVerb.Tap,
                tappedSource: effect.ActivateCondition?.Contains("横置本角色", StringComparison.Ordinal) == true
                    ? Find(sourceUid) : null);
            return after > before ? 200 + Math.Min(4, after - before) * 20 : 0;
        }

        private double LibraryClaimPlacement(string area, PlayerCardData card, int power)
        {
            if (_archetype is not ("black-purple-criminals" or "purple-matriarch") || power <= 0 ||
                !Pending(area, CombatType.Power)) return 0;
            int perRound = 1 + (DrawBlocked(_seat) ? 0 : _snapshot.AreaCards.Count);
            int reserve = 2 + 3 * perRound + _snapshot.AreaCards.Count(c => !DrawBlocked(_seat) &&
                c?.Uid != null && Pending(c.Uid, CombatType.Investigation));
            int deck = DeckSize(_seat);
            if (deck > reserve + perRound) return 0;
            var (mine, enemy) = ClaimMarks(area);
            if (Claimable(area, mine, enemy) || Claimable(area, enemy, mine)) return 0;
            int threshold = Prize(area).Threshold;
            if (threshold <= 0) return 0;
            int need = Math.Max(threshold, enemy + 1) - mine;
            int delta = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            int Turns(int stars) => stars <= 0 ? int.MaxValue : (need + stars - 1) / stars;
            int before = Turns(delta), after = Turns(delta + power);
            if (after >= before) return 0;
            int returns = _field[area].Count(c => c.OwnerId == _seat && ReturnsToLibrary(c));
            if (card == null || !TokenLifecycleRule.IsTokenTemplate(card) && !card.HasUnconditionalInherentKeyword("撤回")) returns++;
            if (returns == 0) return 0;
            double gain = after <= 1 ? 32 + Math.Min(8, returns) * 6 : after <= 2
                ? 16 + Math.Min(8, returns) * 3 : 8 + Math.Min(8, returns) * 2;
            return (deck <= reserve ? 1 : 0.6) * (gain + power * 2);
        }

        private IEnumerable<PlayerCardData> UpcomingLibraryCards(int seat, int count, Func<PlayerCardData, double> prefer)
        {
            var cards = seat == _seat ? _opponent.OwnDeck : _opponent.OpponentDeck;
            if (seat == _seat && !_opponent.ControlsOwnLibrary) return cards.Take(count).Select(c => c.Card);
            var fixedCards = cards.Where(c => c.Position.HasValue && c.Position.Value < count).Select(c => c.Card).ToArray();
            return fixedCards.Concat(cards.Where(c => !c.Position.HasValue).Select(c => c.Card)
                .OrderByDescending(prefer).ThenBy(c => c.UID, StringComparer.Ordinal).Take(Math.Max(0, count - fixedCards.Length)));
        }

        internal bool HasMill(EffectData effect) => effect?.Actions?.Any(a => a?.Verb == ActionVerb.MillTopToGraveyard) == true;

        internal double BestMillValue(EffectData effect)
        {
            if (effect.Target?.Kind != TargetKind.Player) return MillValue(effect);
            if (effect.Target.Restrictions?.Contains(TargetRestriction.Enemy) == true) return MillValue(effect, 3 - _seat);
            if (effect.Target.Restrictions?.Contains(TargetRestriction.Friendly) == true) return MillValue(effect, _seat);
            return Math.Max(MillValue(effect, _seat), MillValue(effect, 3 - _seat));
        }

        internal double MillValue(EffectData effect, int playerTarget = 0)
        {
            if (!HasMill(effect)) return 0;
            int own = 0, enemy = 0, ownFromTop = 0, enemyFromTop = 0;
            var ownMilledSlots = new List<int>();
            var enemyMilledSlots = new List<int>();
            bool predictable = true;
            foreach (var action in effect.Actions)
            {
                if (action == null || action.Optional || action.ThenDependent || !string.IsNullOrEmpty(action.RequirePredicate)) continue;
                int count = Amount(action, 0);
                string side = action.Args?.ElementAtOrDefault(1) ?? "自己";
                bool ownTarget = side is "自己" or "双方" or "每位玩家" || side == "目标玩家" && playerTarget == _seat;
                bool enemyTarget = side is "对手" or "双方" or "每位玩家" || side == "目标玩家" && playerTarget == 3 - _seat;
                if (action.Verb == ActionVerb.Draw)
                {
                    if (ownTarget && !DrawBlocked(_seat)) ownFromTop += count;
                    if (enemyTarget && !DrawBlocked(3 - _seat)) enemyFromTop += count;
                }
                if (action.Verb is ActionVerb.Shuffle or ActionVerb.ShuffleIntoDeck or ActionVerb.Search or
                    ActionVerb.DrawTo or ActionVerb.Predict or ActionVerb.PutCardOnDeckTop) predictable = false;
                if (action.Verb != ActionVerb.MillTopToGraveyard) continue;
                if (ownTarget)
                {
                    own += count;
                    ownMilledSlots.AddRange(Enumerable.Range(ownFromTop, count));
                    ownFromTop += count;
                }
                if (enemyTarget)
                {
                    enemy += count;
                    enemyMilledSlots.AddRange(Enumerable.Range(enemyFromTop, count));
                    enemyFromTop += count;
                }
            }
            if (_snapshot.HeadquartersPlayers?.Contains(3 - _seat) == true) enemy = 0;
            double Utility(int seat, int count)
            {
                int deck = DeckSize(seat);
                int moved = Math.Min(deck, count);
                if (moved == 0) return 0;
                double pressure = moved * (deck - moved <= 1 ? 10 : deck - moved <= 4 ? 5 : 1.0);
                if (seat == _seat && MandatoryLibraryMargin(deck) >= 0 && MandatoryLibraryMargin(deck - moved) < 0)
                    pressure += 90;
                int stocked = Math.Min(7, _cards.Count(c => c.Zone.IsGraveyardLike() && c.ZoneOwnerId == seat));
                int filled = Math.Min(7, stocked + moved);
                int engines = _cards.Count(c => c.ControllerId == seat && ActiveFieldCard(c) &&
                    (IsCard(c, "CQ026") || IsCard(c, "BQ091") || IsCard(c, "BQ075")));
                double infrastructure = engines * (filled * filled - stocked * stocked) * (DrawBlocked(seat) ? 0.16 : 0.30);
                if (_snapshot.GraveyardLocked) return infrastructure - pressure;
                double GraveUse(PlayerCardData card) => (card.PlayableFromGraveyard || card.PlayFromGraveyardOnly ? 8 : 0) +
                    (card.EffectDataList?.Count(e => e?.Scope == ZoneScope.Graveyard) ?? 0) * 4 - Math.Max(0, card.Cost);
                var slots = seat == _seat ? ownMilledSlots : enemyMilledSlots;
                var estimate = EstimateLibrary(seat, slots.Take(moved), GraveUse, c => c.CategoryFlag.HasFlag(CardCategory.Character),
                    canArrange: predictable && slots.SequenceEqual(Enumerable.Range(0, moved)), afterShuffle: !predictable);
                if (estimate == null) return infrastructure - pressure;
                bool hasLootTrigger = !DrawBlocked(seat) && deck - moved > 2 && _cards.Any(card =>
                    card.Zone == CardZone.Hand && card.ZoneOwnerId == seat) &&
                    _cards.Any(card => card.ControllerId == seat && ActiveFieldCard(card) && IsCard(card, "CQ026"));
                double loot = hasLootTrigger ? 6 * estimate.Value.HitChance : 0;
                return estimate.Value.ExpectedValue + loot + infrastructure - pressure;
            }
            return Utility(_seat, own) - Utility(3 - _seat, enemy);
        }
    }
}
