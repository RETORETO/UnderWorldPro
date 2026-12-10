using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Net.Godot
{
    internal static class HardBotLibraryPolicy
    {
        internal static void Attach(GameInitializer game, int seat, string archetype = null)
        {
            var library = game.DeckManager.BotLibrary;
            if (library.CanReorder(seat)) return;
            library.ConfigureContext(seat, (card, request) => Score(game, seat, card, request, archetype),
                () => game.TurnManager.TurnCount > 0 && !game.PlayerManager.IsGameOver);
        }

        private static double Score(GameInitializer game, int seat, CardInstance instance, BotLibraryRequest request,
            string archetype)
        {
            var card = instance?.PlayerTemplate;
            if (card == null) return double.NegativeInfinity;
            var purpose = request.Purpose;
            int cost = Math.Max(0, card.Cost);
            string code = card.UID?.Split('_', 2)[0];
            var field = game.ZoneManager.GetZoneCards(CardZone.AreaZone, seat);
            bool duplicate = !string.IsNullOrEmpty(card.UniqueField) && field.Any(c => !c.IsCovert && c.PlayerTemplate?.UniqueField == card.UniqueField);
            double body = card.Investigation * 1.4 + card.Strength * 1.4 + card.Power * 2 + Math.Max(0, card.Defense) * 0.7;
            if (purpose == BotLibraryPurpose.Placement) return body + cost * 2 + (duplicate ? -30 : 0) +
                (card.EffectDataList?.Any(e => e?.Timing == EffectTiming.EnterTrigger) == true ? 8 : 0) +
                PlacementTempo(game, seat, card, request);
            if (purpose == BotLibraryPurpose.Seal)
            {
                double payoff = card.MagicDomains.Count * 3 + cost;
                if (code == "WM069" && request.Host != null && CardManager.IsFaceUpAreaCharacter(request.Host))
                    payoff += request.Host.EffectiveControllerId == seat ? -35 : 35;
                if (code is "XQ041" or "BQ009") payoff += code == "XQ041" && game.EffectEngine.IsPlayerDrawBlocked(seat) ? 0 : 20;
                if (card.EffectDataList?.Any(e => e?.Scope == ZoneScope.SealedZone && e.PlayPermissionSelfOnly) == true) payoff += 10;
                if (archetype == "purple-matriarch" && card.HasUnconditionalInherentKeyword("灵体"))
                    payoff += field.Count(c => !c.IsCovert && c.PlayerTemplate?.UID?.StartsWith("JZ064_", StringComparison.Ordinal) == true) * 16;
                return payoff;
            }
            if (purpose == BotLibraryPurpose.Graveyard)
            {
                if (game.EffectEngine.IsGraveyardLocked()) return -body - cost;
                int triggers = card.EffectDataList?.Count(e => e?.Scope == ZoneScope.Graveyard || e?.Timing == EffectTiming.OnEnterGraveyard) ?? 0;
                bool revival = field.Any(c => c.PlayerTemplate?.UID?.StartsWith("BQ082_", StringComparison.Ordinal) == true);
                double payload = revival && card.CategoryFlag.HasFlag(CardCategory.Character) && cost >= 4 ? cost * 4 : 0;
                if (duplicate) payload *= 0.4;
                double rumor = card.HasUnconditionalInherentKeyword("传闻") && field.Count > 0 ? 12 : 0;
                double surplus = request.Count > 1 && (card.PlayableFromGraveyard || rumor > 0) ? 3 : 0;
                double reserved = GraveLoyaltyReserve(game, seat, instance) ? 48 : 0;
                double loot = GraveBatchLoot(game, seat, instance, request.Count, field) ? 22 : 0;
                return (card.PlayableFromGraveyard ? 24 : 0) + (card.PlayFromGraveyardOnly ? 18 : 0) +
                    triggers * 9 + payload + rumor + surplus + loot - reserved - body * 0.55 - cost;
            }

            var assets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat);
            int mana = Math.Max(1, Math.Max(game.PlayerManager.GetAvailableMana(seat), assets.Count));
            var hand = game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            double value = body + Math.Min(cost, mana) - Math.Max(0, cost - mana) * 3 - (duplicate ? 11 : 0);
            int identical = hand.Count(c => c.PlayerTemplate?.UID == card.UID);
            value -= Math.Min(12, identical * 3);
            if (request.AdditionalCopies > 0)
            {
                bool permanent = (card.CategoryFlag & (CardCategory.Character | CardCategory.Attachment)) != 0;
                value -= Math.Min(28, request.AdditionalCopies * (permanent ? 5 : cost == 0 ? 0.5 : 2));
                if (permanent)
                    value -= Math.Min(24, Math.Max(0, (identical + request.AdditionalCopies + 1) * cost - mana) * 2);
                if (permanent && !string.IsNullOrEmpty(card.UniqueField)) value -= Math.Min(30, request.AdditionalCopies * 10);
            }
            if (card.CannotBePlayedNormally || card.PlayFromGraveyardOnly) value -= 14;
            if (card.CanPlayAsResponse() && cost <= mana) value += 4;
            if (hand.Count < 3 && !card.HasUnconditionalInherentKeyword("非资产"))
                value += 3 + (assets.Count < 4 ? card.Colors.Count(color => !assets.Any(a => a.PlayerTemplate?.Colors.Contains(color) == true)) * 3 : 0);
            bool loyalty = game.PlayerManager.CanPayLoyalty(seat, card);
            if (!loyalty) value -= Math.Min(10, 3 + cost);
            if (card.EffectDataList?.Any(e => e?.Actions?.Any(a => a?.Verb is ActionVerb.Draw or ActionVerb.Search) == true) == true)
                value += 3;
            if (archetype == "yellow-white-spells" && card.SubCategories.Contains("法术") &&
                field.Any(c => !c.IsCovert && c.PlayerTemplate?.UID?.StartsWith("XG001_", StringComparison.Ordinal) == true))
                value += loyalty && cost <= mana ? 7 : 2;
            if (archetype == "yellow-white-spells" && code == "XG001" || archetype == "blue-dragon-feast" && code == "BQ030")
            {
                int active = field.Count(c => !c.IsCovert && c.IsExertingEffects && c.PlayerTemplate?.UID == card.UID);
                int otherEngines = active + identical;
                int afterEngine = game.PlayerManager.GetAvailableMana(seat) - cost;
                bool fuel = hand.Any(c => c.PlayerTemplate is { } followup && followup.Cost >= 0 &&
                    (code == "XG001" ? followup.CategoryFlag.HasFlag(CardCategory.Sorcery) && followup.SubCategories.Contains("法术")
                        : followup.CategoryFlag.HasFlag(CardCategory.Attachment)) &&
                    followup.Cost - game.EffectEngine.GetCostModification(seat, c, followup.CardName, followup.Organization) <= afterEngine &&
                    game.PlayerManager.CanPayLoyalty(seat, followup));
                value += otherEngines >= 2 ? -25 : game.EffectEngine.IsPlayerDrawBlocked(seat) ? -8
                    : fuel && loyalty ? otherEngines == 0 ? 45 : 15 : otherEngines == 0 ? 6 : -9;
            }
            if (archetype is "white-anglican" or "yellow-white-spells" && code == "XG022")
            {
                bool shieldInLibrary = game.ZoneManager.GetZoneCards(CardZone.Deck, seat)
                    .Any(c => c.PlayerTemplate?.UID?.StartsWith("JC078_", StringComparison.Ordinal) == true);
                value += !shieldInLibrary ? -20 : identical > 0 || duplicate ? -15 : game.TurnManager.TurnCount <= 3 ? 12 : 5;
            }
            if (archetype == "yellow-white-spells" && code == "XQ002" && identical == 0 && loyalty)
            {
                var turn = game.TurnManager;
                int phase = (int)turn.CurrentPhase;
                if (turn.CurrentPhase == (turn.FirstPlayerId == seat ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond) &&
                    BotTactics.WheelAlreadyTargeted(turn.PublicHistory, turn.TurnCount, phase, seat, 3 - seat) &&
                    !BotTactics.WheelAlreadyTargeted(turn.PublicHistory, turn.TurnCount, phase, seat, seat)) value += 80;
            }
            if (archetype == "shoggoth-locking" && code == "BQ064" &&
                CouncilMarks.CountFor(game.ZoneManager, seat, CouncilMarks.Runaway) >= 2) value += 14;
            if (purpose == BotLibraryPurpose.Duel && request.DuelPoints != null)
            {
                int ours = request.OwnDuelPoints;
                int enemy = request.OpposingDuelPoints;
                int strength = request.DuelPoints(instance);
                if (ours <= enemy) value += Math.Max(0, strength - ours) * 12 + (strength > enemy ? 140 : 0);
            }
            return value;
        }

        private static bool GraveLoyaltyReserve(GameInitializer game, int seat, CardInstance candidate)
        {
            if (!EstablishAssetEligibility.IsEligible(candidate)) return false;
            var hand = game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (hand.Count == 0) return false;
            var material = hand.Concat(game.ZoneManager.GetZoneCards(CardZone.Deck, seat))
                .Where(EstablishAssetEligibility.IsEligible).ToArray();
            var colors = game.PlayerManager.GetColorLoyalty(seat);
            var domains = game.PlayerManager.GetDomainLoyalty(seat);
            var ignored = game.EffectEngine.GetIgnoredLoyaltyColors(seat);
            var card = candidate.PlayerTemplate;
            return hand.Any(target => target.PlayerTemplate is { } template &&
                !template.CannotBePlayedNormally && !template.PlayFromGraveyardOnly &&
                (template.ColorLoyaltyRequirements.Any(need => need != null && ignored?.Contains(need.Color) != true &&
                    card.Colors.Contains(need.Color) && colors.GetValueOrDefault(need.Color) < need.Amount &&
                    colors.GetValueOrDefault(need.Color) + material.Count(row => row != target && row != candidate &&
                        row.PlayerTemplate?.Colors.Contains(need.Color) == true) == need.Amount - 1) ||
                 template.DomainLoyaltyRequirements.Any(need => need != null && card.MagicDomains.Contains(need.Domain) &&
                    domains.GetValueOrDefault(need.Domain) < need.Amount &&
                    domains.GetValueOrDefault(need.Domain) + material.Count(row => row != target && row != candidate &&
                        row.PlayerTemplate?.MagicDomains.Contains(need.Domain) == true) == need.Amount - 1)));
        }

        private static double PlacementTempo(GameInitializer game, int seat, PlayerCardData card, BotLibraryRequest request)
        {
            if (string.IsNullOrEmpty(request.AreaUid)) return 0;
            var turn = game.TurnManager;
            int slot = game.AreaManager.GetSlotIndex(request.AreaUid);
            if (slot <= 0 || turn.CurrentPhase > TurnManager.TurnPhase.CombatPower) return 0;
            bool Pending(TurnManager.TurnPhase phase) => turn.CurrentCombatAreaNo <= 0 ||
                slot > turn.CurrentCombatAreaNo || slot == turn.CurrentCombatAreaNo && turn.CurrentPhase < phase;
            var own = AreaStatsCalculator.GetAreaStats(game.ZoneManager, game.PlayerManager, request.AreaUid, seat);
            var foe = AreaStatsCalculator.GetAreaStats(game.ZoneManager, game.PlayerManager, request.AreaUid, 3 - seat);
            bool first = turn.FirstPlayerId == seat;
            int inv = request.CovertPlacement ? 0 : card.Investigation + (first ? card.FirstStrikeInvestigation : 0);
            int battle = request.CovertPlacement ? 0 : card.Strength + (first ? card.FirstStrikeStrength : 0);
            int power = request.CovertPlacement ? 1 : card.Power + (first ? card.FirstStrikePower : 0);
            double value = 0;
            if (Pending(TurnManager.TurnPhase.CombatInvestigation) && own.inv <= foe.inv && own.inv + inv > foe.inv &&
                !game.EffectEngine.IsPlayerDrawBlocked(seat)) value += turn.GetDeckOf(seat).Count <= 2 ? -30 : 14;
            if (Pending(TurnManager.TurnPhase.CombatStrength) && own.bat <= foe.bat && own.bat + battle > foe.bat) value += 18;
            if (Pending(TurnManager.TurnPhase.CombatStrength) && card.CategoryFlag.HasFlag(CardCategory.Character) &&
                foe.bat > own.bat + battle && foe.bat - own.bat - battle >= (request.CovertPlacement ? 1 : card.Defense)) value -= 18;
            if (Pending(TurnManager.TurnPhase.CombatPower) && own.pow <= foe.pow && own.pow + power > foe.pow) value += 16;
            return value;
        }

        private static bool GraveBatchLoot(GameInitializer game, int seat, CardInstance candidate, int count,
            IEnumerable<CardInstance> field)
        {
            bool Character(CardInstance row) => row?.PlayerTemplate?.CategoryFlag.HasFlag(CardCategory.Character) == true;
            if (!Character(candidate) || game.EffectEngine.IsPlayerDrawBlocked(seat) ||
                !field.Any(row => !row.IsCovert && row.IsExertingEffects &&
                    row.PlayerTemplate?.UID?.StartsWith("CQ026_", StringComparison.Ordinal) == true) ||
                game.ZoneManager.GetZoneCards(CardZone.Hand, seat).Count == 0) return false;
            var deck = game.ZoneManager.GetZoneCards(CardZone.Deck, seat);
            if (deck.Count <= count + 2) return false;
            var library = game.DeckManager.BotLibrary;
            if (deck.Take(count).Any(row => library.IsObserved(seat, row) && Character(row))) return false;
            var target = deck.Where(row => Character(row) && !library.IsObserved(seat, row))
                .OrderByDescending(row => row.PlayerTemplate.PlayableFromGraveyard || row.PlayerTemplate.HasUnconditionalInherentKeyword("传闻"))
                .ThenBy(row => row.PlayerTemplate.Cost).ThenBy(row => row.UID, StringComparer.Ordinal).FirstOrDefault();
            return candidate == target;
        }
    }
}
