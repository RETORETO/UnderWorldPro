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

    /// <summary>Private information used in local BOT scoring. It never becomes a legal target or a network field.</summary>
    internal sealed class BotOpponentInfo
    {
        internal int Mana { get; init; }
        internal int CheapestQuickDisruption { get; init; } = int.MaxValue;
        internal IReadOnlyList<(string Area, int RevealCost, int Strength, int Investigation, int Power)> CovertCards { get; init; }
            = Array.Empty<(string, int, int, int, int)>();

        internal static BotOpponentInfo Read(GameInitializer game, GameSnapshot view, int seat)
        {
            var turn = game?.TurnManager;
            if (turn == null || view == null || turn.TurnCount != view.TurnCount ||
                (int)turn.CurrentPhase != view.CurrentPhase || turn.PriorityPlayerId != view.PriorityPlayerId)
                return null;

            int opponent = 3 - seat;
            var zones = game.ZoneManager;
            return new BotOpponentInfo
            {
                Mana = game.PlayerManager.GetAvailableMana(opponent),
                CheapestQuickDisruption = zones.GetZoneCards(CardZone.Hand, opponent)
                    .Select(card => card.PlayerTemplate)
                    .Where(card => card is { Cost: >= 0, CannotBePlayedNormally: false } && card.CanPlayAsResponse()
                        && card.EffectDataList?.Any(effect => effect?.Actions?.Any(action =>
                            action?.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.DealDamage) == true) == true)
                    .Select(card => card.Cost).DefaultIfEmpty(int.MaxValue).Min(),
                CovertCards = zones.GetZoneCards(CardZone.AreaZone, opponent)
                    .Where(card => card.IsCovert && card.PlayerTemplate != null)
                    .Select(card => (card.ZoneDetailId, card.PlayerTemplate.Cost, card.PlayerTemplate.Strength,
                        card.PlayerTemplate.Investigation, card.PlayerTemplate.Power)).ToArray()
            };
        }
    }

    internal sealed class BotDifficultyPolicy
    {
        private readonly BotDifficulty _difficulty;
        private readonly int _seat;
        private readonly BotOpponentInfo _opponent;
        private readonly ILookup<string, ZoneCardRef> _areas;

        internal BotDifficultyPolicy(BotDifficulty difficulty, GameSnapshot snapshot, int seat, BotOpponentInfo opponent)
        {
            _difficulty = difficulty;
            _seat = seat;
            _opponent = opponent;
            _areas = (snapshot.Zones ?? new List<ZoneCardRef>())
                .Where(card => card is { Zone: CardZone.AreaZone, IsHidden: false, IsCovert: false })
                .ToLookup(card => card.ZoneDetailId);
        }

        internal double CharacterPlay(PlayerCardData card, string area, int cost)
        {
            if (card == null || area == null) return 0;
            double value = CovertPlacement(area);
            if (_opponent?.CheapestQuickDisruption <= _opponent?.Mana && cost > 0)
                value -= Math.Min(9, cost * (_difficulty == BotDifficulty.Hard ? 2 : 1));

            if (_difficulty != BotDifficulty.Hard) return value;

            // Estimate the marginal swing on each axis after an affordable enemy reveal.
            var own = _areas[area].Where(c => c.ControllerId == _seat && !c.IsTapped).ToArray();
            var enemy = _areas[area].Where(c => c.ControllerId != _seat && !c.IsTapped).ToArray();
            var likelyReveal = _opponent?.CovertCards.Where(c => c.Area == area && c.RevealCost >= 0 && c.RevealCost <= _opponent.Mana)
                .OrderByDescending(c => c.Strength + c.Investigation + c.Power).FirstOrDefault() ?? default;
            return value
                + Swing(own.Sum(c => c.CurrentStrength), enemy.Sum(c => c.CurrentStrength) + likelyReveal.Strength, card.Strength, 6)
                + Swing(own.Sum(c => c.CurrentInvestigation), enemy.Sum(c => c.CurrentInvestigation) + likelyReveal.Investigation, card.Investigation, 4)
                + Swing(own.Sum(c => c.CurrentPower), enemy.Sum(c => c.CurrentPower) + likelyReveal.Power, card.Power, 5);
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
