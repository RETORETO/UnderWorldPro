using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Net.Godot
{
    public enum BotDifficulty
    {
        Normal,
        Medium,
        Hard
    }

    /// <summary>Private card identity without a network target handle.</summary>
    internal record BotKnownCard(PlayerCardData Card, CardZone Zone, string Area, int Cost, int? Position)
    {
        internal bool BlockedByLoyalty { get; init; }
        internal bool GrantedQuickPlay { get; init; }
        internal int? DuelPoints { get; init; }
    }

    /// <summary>Private information used in local BOT scoring. It never becomes a legal target or a network field.</summary>
    internal sealed class BotOpponentInfo
    {
        // Template codes only, never opponent hand handles or a target map.
        internal IReadOnlySet<string> InspectedHand { get; init; }
        internal IReadOnlySet<string> RecentThreats { get; init; }
        internal int Mana { get; init; }
        internal int CheapestQuickDisruption { get; init; } = int.MaxValue;
        internal IReadOnlyList<int> HandCosts { get; init; } = Array.Empty<int>();
        internal int EstimatedDuelStrength { get; init; }
        internal int? ChosenDuelStrength { get; init; }
        internal string ChosenDuelCard { get; init; }
        internal IReadOnlyList<BotKnownCard> Hand { get; init; } = Array.Empty<BotKnownCard>();
        internal IReadOnlyList<BotKnownCard> FaceDown { get; init; } = Array.Empty<BotKnownCard>();
        internal IReadOnlyList<BotKnownCard> Sealed { get; init; } = Array.Empty<BotKnownCard>();
        internal IReadOnlyList<BotKnownCard> OpponentDeck { get; init; } = Array.Empty<BotKnownCard>();
        internal IReadOnlyList<BotKnownCard> OwnDeck { get; init; } = Array.Empty<BotKnownCard>();
        internal IReadOnlyDictionary<string, int> OwnHandDuelPoints { get; init; }
        internal bool ControlsOwnLibrary { get; init; }
        internal IReadOnlyList<int> OwnTopCharacterCosts { get; init; }
        internal IReadOnlyList<(string Area, int RevealCost, int Strength, int Investigation, int PowerDelta)> CovertCards { get; init; }
            = Array.Empty<(string, int, int, int, int)>();

        internal static int PrintedDuelPoints(PlayerCardData card) => card == null ? 0 : Math.Max(0, card.Cost) + card.SecretValue;

        internal static int TopDuelPoints(IReadOnlyList<BotKnownCard> deck, Func<PlayerCardData, int> bonus = null)
        {
            int Score(BotKnownCard card) => (card.DuelPoints ?? PrintedDuelPoints(card.Card)) + (bonus?.Invoke(card.Card) ?? 0);
            if (deck.FirstOrDefault(card => card.Position == 0) is { } top) return Score(top);
            return deck.Where(card => card.Position == null).Select(Score).DefaultIfEmpty(0).Max();
        }

        // Competitive play receives only the seat-filtered snapshot, never the game host.
        internal static BotOpponentInfo Visible(GameSnapshot view, int seat, BotDifficulty difficulty,
            IReadOnlySet<string> inspectedHand = null, IReadOnlySet<string> recentThreats = null)
        {
            if (difficulty == BotDifficulty.Normal || seat is not (1 or 2) || view?.View?.ViewerPlayerId != seat)
                return null;
            int enemy = 3 - seat;
            var known = new List<BotKnownCard>();
            var threats = new List<(string, int, int, int, int)>();
            foreach (var z in view.Zones ?? new List<ZoneCardRef>())
            {
                if (z == null || z.IsHidden || z.ControllerId != enemy || !SnapshotFilter.IsAreaCovert(z)
                    || string.IsNullOrEmpty(z.TemplateUid) || view.View.InspectableCovertUids?.Contains(z.Uid) != true
                    || Script.IO.CardTemplateLookup.ResolveByUid(z.TemplateUid) is not PlayerCardData card) continue;
                known.Add(new BotKnownCard(card, z.Zone, z.ZoneDetailId, card.Cost, null));
                if (!z.IsTapped) threats.Add((z.ZoneDetailId, -1, card.Strength, card.Investigation,
                    card.Power - (z.CovertPowerSuppressed ? 0 : 1)));
            }
            return new BotOpponentInfo
            {
                Mana = view.Players?.Find(p => p?.PlayerId == enemy)?.AvailableMana ?? 0,
                FaceDown = known, CovertCards = threats, InspectedHand = inspectedHand, RecentThreats = recentThreats,
            };
        }

        // Historical parity fixtures only. Never wire this into a client.
        internal static BotOpponentInfo Read(GameInitializer game, GameSnapshot view, int seat, BotDifficulty difficulty)
        {
            var turn = game?.TurnManager;
            if (turn == null || view == null || turn.TurnCount != view.TurnCount ||
                (int)turn.CurrentPhase != view.CurrentPhase || turn.PriorityPlayerId != view.PriorityPlayerId)
                return null;

            int opponent = 3 - seat;
            var zones = game.ZoneManager;
            var library = game.DeckManager.BotLibrary;
            var effects = game.EffectEngine;
            // One synchronous board read. Dispose before planning or submitting input.
            using var projection = effects.BeginLegalityProjection();
            bool controlsOwnLibrary = library.CanReorder(seat);
            BotKnownCard Describe(Script.Game.Entities.CardInstance instance, int? position = null)
            {
                var card = instance.PlayerTemplate;
                int cost = card.Cost;
                if (cost >= 0 && instance.CurrentZone == CardZone.Hand)
                    cost = Math.Max(0, cost - effects.GetCostModification(instance.ControllerId, instance, card.CardName, card.Organization));
                string area = instance.AttachedTo?.ZoneDetailId ?? instance.ZoneDetailId;
                return new BotKnownCard(card, instance.CurrentZone, area, cost, position);
            }

            var hand = zones.GetZoneCards(CardZone.Hand, opponent).Where(c => c.PlayerTemplate != null)
                .Select(c => Describe(c) with
                {
                    BlockedByLoyalty = !turn.CanPayNormalPlayLoyalty(opponent, c.PlayerTemplate),
                    GrantedQuickPlay = turn.HasQuickPlayPermission(c),
                    DuelPoints = effects.QuoteBotDuelPoints(c, opponent),
                }).ToArray();
            bool concealOrder = difficulty == BotDifficulty.Hard && library.CanReorder(opponent);
            var deck = zones.GetZoneCards(CardZone.Deck, opponent)
                .Select((c, position) => (c, position)).Where(x => x.c.PlayerTemplate != null)
                .Select(x => Describe(x.c, !concealOrder || library.IsObserved(opponent, x.c) ? x.position : null) with
                {
                    DuelPoints = x.position == 0 && (!concealOrder || library.IsObserved(opponent, x.c))
                        ? effects.QuoteBotDuelPoints(x.c, opponent) : null,
                });
            if (concealOrder)
                deck = deck.OrderBy(c => c.Card.UID, StringComparer.Ordinal).ThenBy(c => c.Position);
            var ownDeck = zones.GetZoneCards(CardZone.Deck, seat);
            var selected = effects.KnownBotDuelSelection(opponent);
            // 只从本席可见快照取得暗藏者，再复核当前授权，旧快照不能延续已失效的检视。
            // 对手秘密计划、手牌和牌库仍使用原有难度规则。
            var inspected = (view.Zones ?? new List<ZoneCardRef>()).Where(c => c is { IsHidden: false } && c.ControllerId == opponent
                    && SnapshotFilter.IsAreaCovert(c) && !string.IsNullOrEmpty(c.Uid) && !string.IsNullOrEmpty(c.TemplateUid))
                .Select(c => game.CardManager.GetInstance(c.Uid))
                .Where(c => CardManager.IsCovertOnFieldForPaidReveal(c) && c.EffectiveControllerId == opponent
                    && CovertInspectRule.CanViewerSeeCardFace(c, seat, game.CardManager) && c.PlayerTemplate != null)
                .ToArray();
            var faceDown = inspected.Concat(zones.GetZoneCards(CardZone.AttachedZone, opponent)
                    .Where(c => c.IsPlanFaceDown && !c.IsCovert && c.PlayerTemplate != null))
                .Select(c => Describe(c)).ToArray();
            int mana = game.PlayerManager.GetAvailableMana(opponent);
            return new BotOpponentInfo
            {
                Mana = mana,
                Hand = hand,
                HandCosts = hand.Where(c => c.Cost >= 0 && !c.Card.CannotBePlayedNormally && c.Cost <= mana + 1)
                    .Select(c => c.Card.Cost).ToArray(),
                EstimatedDuelStrength = hand.Select(c => c.DuelPoints ?? 0)
                    .DefaultIfEmpty(0).Max(),
                ChosenDuelStrength = selected?.Score,
                ChosenDuelCard = selected?.Name,
                FaceDown = faceDown,
                Sealed = zones.GetZoneCards(CardZone.SealedZone, 0)
                    .Where(c => c.PlayerTemplate != null && c.OwnerId == opponent).Select(c => Describe(c)).ToArray(),
                OpponentDeck = deck.ToArray(),
                OwnDeck = ownDeck.Select((c, i) => (c, i)).Where(x => x.c.PlayerTemplate != null)
                    .Select(x => Describe(x.c, !controlsOwnLibrary || library.IsObserved(seat, x.c) ? x.i : null) with
                    {
                        DuelPoints = x.i == 0 && (!controlsOwnLibrary || library.IsObserved(seat, x.c))
                            ? effects.QuoteBotDuelPoints(x.c, seat) : null,
                    }).ToArray(),
                OwnHandDuelPoints = zones.GetZoneCards(CardZone.Hand, seat).Where(c => c.PlayerTemplate != null)
                    .ToDictionary(c => c.UID, c => effects.QuoteBotDuelPoints(c, seat)),
                ControlsOwnLibrary = controlsOwnLibrary,
                OwnTopCharacterCosts = difficulty == BotDifficulty.Hard
                    ? ownDeck.Take(7)
                        .Select(card => card.PlayerTemplate is { } template && template.CategoryFlag.HasFlag(CardCategory.Character)
                            ? template.Cost : -1).ToArray()
                    : null,
                CheapestQuickDisruption = hand
                    .Where(c => c.Cost >= 0 && !c.Card.CannotBePlayedNormally && c.Card.CanPlayAsResponse()
                        && c.Card.EffectDataList?.Any(effect => effect?.Actions?.Any(action =>
                            action?.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.DealDamage) == true) == true)
                    .Select(c => c.Cost).DefaultIfEmpty(int.MaxValue).Min(),
                CovertCards = inspected.Where(card => !card.IsTapped)
                    .Select(card => (card.ZoneDetailId, turn.QuoteBasicPaidReveal(card) ?? -1, card.PlayerTemplate.Strength,
                        card.PlayerTemplate.Investigation, card.PlayerTemplate.Power - (card.CovertPowerSuppressed ? 0 : 1))).ToArray()
            };
        }
    }

    internal sealed class BotDifficultyPolicy
    {
        private readonly BotDifficulty _difficulty;
        private readonly int _seat;
        private readonly BotOpponentInfo _opponent;
        private readonly ILookup<string, ZoneCardRef> _areas;
        private readonly ILookup<(string Area, int Seat), ZoneCardRef> _covertPower;
        private readonly BotTactics.GraveRecovery _graveArrival;
        private readonly GameSnapshot _snapshot;

        internal BotDifficultyPolicy(BotDifficulty difficulty, GameSnapshot snapshot, int seat, BotOpponentInfo opponent,
            BotTactics.GraveRecovery graveArrival = null)
        {
            _difficulty = difficulty;
            _snapshot = snapshot;
            _seat = seat;
            _opponent = opponent;
            _graveArrival = graveArrival;
            _areas = (snapshot.Zones ?? new List<ZoneCardRef>())
                .Where(card => card is { Zone: CardZone.AreaZone, IsHidden: false, IsCovert: false })
                .ToLookup(card => card.ZoneDetailId);
            if (difficulty == BotDifficulty.Hard)
                _covertPower = (snapshot.Zones ?? new List<ZoneCardRef>())
                    .Where(card => SnapshotFilter.IsAreaCovert(card) && !card.IsTapped && !card.CovertPowerSuppressed)
                    .ToLookup(card => (card.ZoneDetailId, card.ControllerId));
        }

        internal double CharacterPlay(PlayerCardData card, string area, int cost, string revealingUid = null)
        {
            if (card == null || area == null) return 0;
            double value = CovertPlacement(area);
            bool opponentPassed = (_snapshot.PassedSeatsMask & (1 << (2 - _seat))) != 0;
            if (!opponentPassed && _opponent?.CheapestQuickDisruption <= _opponent?.Mana && cost > 0)
                value -= Math.Min(9, cost * (_difficulty == BotDifficulty.Hard ? 2 : 1));

            if (_difficulty != BotDifficulty.Hard) return value;

            // Estimate the marginal swing on each axis after an affordable enemy reveal.
            var own = _areas[area].Where(c => c.ControllerId == _seat && !c.IsTapped).ToArray();
            var enemy = _areas[area].Where(c => c.ControllerId != _seat && !c.IsTapped).ToArray();
            var ownCovert = _covertPower[(area, _seat)];
            int powerGain = card.Power - (revealingUid != null && ownCovert.Any(c => c.Uid == revealingUid) ? 1 : 0);
            int enemyCovert = _covertPower[(area, 3 - _seat)].Count();
            // 各自按现身那一张的势力净变化估值，避免误扣同区另一张未受压制的暗藏者。
            var likelyReveal = _opponent?.CovertCards.Where(c => c.Area == area && c.RevealCost >= 0 && c.RevealCost <= _opponent.Mana)
                .OrderByDescending(c => c.Strength + c.Investigation + c.PowerDelta).FirstOrDefault() ?? default;
            bool canUnseal = _opponent != null && enemy.Any(c =>
                (Script.IO.CardTemplateLookup.ResolveByUid(c.TemplateUid) as PlayerCardData)?.EffectDataList?.Any(e =>
                    e != null && e.Cost <= _opponent.Mana && e.Actions?.Any(a => a?.Verb == ActionVerb.UnsealToArea) == true) == true);
            var sealedArrival = canUnseal ? _opponent.Sealed.Where(c => c.Card.CategoryFlag.HasFlag(CardCategory.Character))
                .OrderByDescending(c => c.Card.Strength + c.Card.Investigation + c.Card.Power).FirstOrDefault()?.Card : null;
            int enemySeat = 3 - _seat;
            int enemyAction = (int)(_snapshot.FirstPlayerId == enemySeat ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
            bool actionAvailable = _snapshot.CurrentPhase < enemyAction || _snapshot.CurrentPhase == enemyAction && !opponentPassed;
            var handArrival = actionAvailable ? _opponent?.Hand.Where(held => !held.BlockedByLoyalty &&
                    held.Cost >= 0 && held.Cost <= _opponent.Mana && held.Card.ExtraCost == null &&
                    !held.Card.CannotBePlayedNormally && !held.Card.PlayFromGraveyardOnly &&
                    held.Card.CategoryFlag.HasFlag(CardCategory.Character) && !held.Card.HasUnconditionalInherentKeyword("迟缓") &&
                    (string.IsNullOrEmpty(held.Card.UniqueField) || !_areas.SelectMany(group => group).Any(inPlay =>
                        inPlay.ControllerId == enemySeat && (Script.IO.CardTemplateLookup.ResolveByUid(inPlay.TemplateUid)
                            as PlayerCardData)?.UniqueField == held.Card.UniqueField)))
                .Select(held => held.Card)
                .OrderByDescending(held => held.Strength * 2 + held.Investigation + held.Power * 2).FirstOrDefault() : null;
            // An enemy can spend the same current mana on a reveal, a sealed card, or recovery.
            int RecoveredIcon(int amount) => (int)Math.Round(amount * (_graveArrival?.Confidence ?? 0) *
                (_graveArrival?.EntersTapped == true ? 0 : 1), MidpointRounding.AwayFromZero);
            var arrival = new[]
            {
                (likelyReveal.Strength, likelyReveal.Investigation, likelyReveal.PowerDelta),
                (sealedArrival?.Strength ?? 0, sealedArrival?.Investigation ?? 0, sealedArrival?.Power ?? 0),
                (handArrival?.Strength ?? 0, handArrival?.Investigation ?? 0, handArrival?.Power ?? 0),
                (RecoveredIcon(_graveArrival?.Card.Strength ?? 0), RecoveredIcon(_graveArrival?.Card.Investigation ?? 0),
                    RecoveredIcon(_graveArrival?.Card.Power ?? 0)),
            }.OrderByDescending(c => c.Item1 * 2 + c.Item2 + c.Item3 * 2).First();
            return value
                + Swing(own.Sum(c => c.CurrentStrength), enemy.Sum(c => c.CurrentStrength) + arrival.Item1, card.Strength, 6)
                + Swing(own.Sum(c => c.CurrentInvestigation), enemy.Sum(c => c.CurrentInvestigation) + arrival.Item2, card.Investigation, 4)
                + Swing(own.Sum(c => c.CurrentPower) + ownCovert.Count(), enemy.Sum(c => c.CurrentPower) + enemyCovert + arrival.Item3, powerGain, 5);
        }

        internal double CovertPlacement(string area)
        {
            int mine = _areas[area].Where(card => card.ControllerId == _seat && !card.IsTapped)
                .Sum(card => card.CurrentStrength);
            int enemy = _areas[area].Where(card => card.ControllerId != _seat && !card.IsTapped)
                .Sum(card => card.CurrentStrength);
            int hidden = _opponent?.CovertCards.Where(card => card.Area == area)
                .Select(card => card.Strength).DefaultIfEmpty(0).Max() ?? 0;
            return -Math.Clamp(enemy + hidden - mine, 0, 8);
        }

        private static int Swing(int mine, int enemy, int gain, int weight)
        {
            if (gain <= 0) return 0;
            if (mine <= enemy && mine + gain > enemy) return weight;
            return mine + gain == enemy ? weight / 2 : 0;
        }
    }
}
