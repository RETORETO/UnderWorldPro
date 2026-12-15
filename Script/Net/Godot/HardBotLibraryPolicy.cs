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
                double payload = revival && card.CategoryFlag.HasFlag(CardCategory.Character) &&
                    !card.SubCategories.Contains("学者") && cost >= 4 ? cost * 4 : 0;
                if (duplicate) payload *= 0.4;
                double rumor = card.HasUnconditionalInherentKeyword("传闻") && field.Count > 0 ? 12 : 0;
                double surplus = request.Count > 1 && (card.PlayableFromGraveyard || rumor > 0) ? 3 : 0;
                double reserved = GraveLoyaltyReserve(game, seat, instance) ? 48 : 0;
                double loot = GraveBatchLoot(game, seat, instance, request, field);
                if (code == "XQ002" && !game.ZoneManager.GetZoneCards(CardZone.Hand, seat)
                    .Concat(game.ZoneManager.GetZoneCards(CardZone.Deck, seat)).Any(other => other != instance &&
                        other.PlayerTemplate?.UID == card.UID)) reserved += 100;
                double readyCriminalPayload = archetype == "black-purple-criminals" && code is "WM060" or "BQ086"
                    ? CriminalPayloadPriority(game, seat, code, field) : 0;
                return (card.PlayableFromGraveyard ? 24 : 0) + (card.PlayFromGraveyardOnly ? 18 : 0) +
                    triggers * 9 + payload + rumor + surplus + loot + readyCriminalPayload - reserved - body * 0.55 - cost;
            }

            var assets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat);
            int mana = Math.Max(1, Math.Max(game.PlayerManager.GetAvailableMana(seat), assets.Count));
            var hand = game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            double value = body + Math.Min(cost, mana) - Math.Max(0, cost - mana) * 3 - (duplicate ? 11 : 0);
            int identical = hand.Count(c => c.PlayerTemplate?.UID == card.UID);
            if (archetype == "red-monastery" && purpose is BotLibraryPurpose.Draw or BotLibraryPurpose.Investigation or BotLibraryPurpose.Search &&
                game.ZoneManager.GetZoneCards(CardZone.CouncilZone, seat).Any(c =>
                    c.CouncilTemplate?.UID?.StartsWith("MSJZ03_", StringComparison.Ordinal) == true))
            {
                if (!card.SubCategories.Contains("灾难"))
                {
                    bool priestFuel = card.Organization == "鸣钟教派" && !hand.Any(c => c.PlayerTemplate?.Organization == "鸣钟教派") &&
                        game.ZoneManager.GetZoneCards(CardZone.CouncilZone, seat).Any(c => !c.IsTapped);
                    return value + (priestFuel ? 25 : -100);
                }
                int discount = 0;
                if (card.ExtraCost?.DiscountExpr?.Split(':') is ["乘算", var step, "计数", "已毁灭地区"] &&
                    Script.IO.WebSafeText.TryParseInt(step, out int perArea))
                    discount = perArea * game.TurnManager.AreaManagerRef.CountDestroyedAreas();
                int payable = Math.Max(0, CurrentPrice(game, seat, instance) - discount);
                if (payable > mana + 1) value -= 30;
                else value += code switch
                {
                    "BQ047" when game.ZoneManager.GetZoneCards(CardZone.AssetZone, 3 - seat).Count >= 4 => identical == 0 ? 125 : 10,
                    "XG014" => identical == 0 ? Math.Max(45, 115 - field.Count(c => c.PlayerTemplate?.UID == card.UID) * 25) : 15,
                    _ => identical == 0 ? 55 : 0,
                };
                return value;
            }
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
            if (hand.Count < 3 && IsAssetMaterial(instance))
                value += 3 + (assets.Count < 4 ? card.Colors.Count(color => !assets.Any(a => a.PlayerTemplate?.Colors.Contains(color) == true)) * 3 : 0);
            bool loyalty = game.PlayerManager.CanPayLoyalty(seat, card);
            if (!loyalty) value -= Math.Min(10, 3 + cost);
            var turnPhase = game.TurnManager.CurrentPhase;
            var ownAction = game.TurnManager.FirstPlayerId == seat ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
            if (purpose == BotLibraryPurpose.Draw && turnPhase <= ownAction &&
                loyalty && !card.CannotBePlayedNormally && !card.PlayFromGraveyardOnly && card.Cost >= 0)
            {
                int current = game.PlayerManager.GetAvailableMana(seat);
                int quoted = Math.Max(0, card.Cost - game.EffectEngine.GetCostModification(seat, instance, card.CardName, card.Organization));
                if (quoted <= current) value += 3 + Math.Min(3, Math.Max(0, cost - quoted));
            }
            if (card.EffectDataList?.Any(e => e?.Actions?.Any(a => a?.Verb is ActionVerb.Draw or ActionVerb.Search) == true) == true)
                value += 3;
            if (archetype == "yellow-white-spells" && card.SubCategories.Contains("法术") &&
                field.Any(c => !c.IsCovert && c.PlayerTemplate?.UID?.StartsWith("XG001_", StringComparison.Ordinal) == true))
                value += SilverFuelValue(game, seat, instance, request, hand, loyalty);
            if (purpose is BotLibraryPurpose.Draw or BotLibraryPurpose.Investigation or BotLibraryPurpose.Search)
                value += MatchupAnswerValue(game, seat, instance, loyalty, purpose);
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
            if (purpose is BotLibraryPurpose.Draw or BotLibraryPurpose.Investigation or BotLibraryPurpose.Search)
                value += DrawCurve(game, seat, instance, archetype, identical + request.AdditionalCopies,
                    field, loyalty);
            if (purpose == BotLibraryPurpose.Duel && request.DuelPoints != null)
            {
                int ours = request.OwnDuelPoints;
                int enemy = request.OpposingDuelPoints;
                int strength = request.DuelPoints(instance);
                if (ours <= enemy) value += Math.Max(0, strength - ours) * 12 + (strength > enemy ? 140 : 0);
            }
            return value;
        }

        private static double DrawCurve(GameInitializer game, int seat, CardInstance instance, string archetype, int copies,
            List<CardInstance> field, bool loyal)
        {
            var card = instance.PlayerTemplate;
            if (game.EffectEngine.IsPlayerDrawBlocked(seat) && game.TurnManager.TurnCount > 3 || copies > 0 ||
                field.Any(row => row.PlayerTemplate?.UID == card.UID && row.IsExertingEffects)) return 0;
            int turn = game.TurnManager.TurnCount;
            string code = card.UID.Split('_', 2)[0];
            int ordinary = game.PlayerManager.GetAvailableMana(seat);
            int developed = Math.Max(ordinary, game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat).Count);
            int price = CurrentPrice(game, seat, instance);
            var hand = game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (archetype == "white-anglican")
            {
                if (code == "XQ028" && turn <= 2) return 27;
                if (code == "JC081" && turn >= 2)
                {
                    int eligible = hand.Count(row => row.PlayerTemplate is { } held &&
                        (held.Organization == "圣贤" || held.MagicDomains.Contains(MagicDomain.Divine)));
                    if (loyal && price - eligible <= developed) return turn >= 3 ? 37 : 18;
                }
            }
            if (archetype == "green-black-renown")
            {
                if (code == "BH007" && turn <= 2) return turn == 1 ? 35 : 14;
                if (code == "JC014" && turn <= 3) return 24;
                if (code == "BH009" && turn <= 3 && field.Any(row => row.IsExertingEffects &&
                    row.PlayerTemplate?.HasUnconditionalInherentKeyword("威名") == true)) return 28;
                if (code == "BH011" && turn >= 3 && loyal && price <= developed + 1) return 31;
                if (turn == 1 && card.Colors.Contains(CardColor.Green) && code is not ("BH007" or "JC014") &&
                    game.PlayerManager.GetColorLoyalty(seat).GetValueOrDefault(CardColor.Green) == 0 &&
                    game.PlayerManager.HasEstablishAssetCharge(seat) && IsAssetMaterial(instance) &&
                    hand.Any(row => row.PlayerTemplate?.UID?.StartsWith("BH007_", StringComparison.Ordinal) == true) &&
                    !hand.Any(row => row.PlayerTemplate?.Colors.Contains(CardColor.Green) == true &&
                        row.PlayerTemplate.UID?.StartsWith("BH007_", StringComparison.Ordinal) != true &&
                        IsAssetMaterial(row))) return 30 - price;
            }
            if (archetype == "black-purple-criminals")
            {
                if (code is "WM060" or "BQ086") return -25;
                if (code == "BQ082" && loyal && price <= developed && game.ZoneManager.GetGraveyardCards(seat)
                    .Any(row => row.PlayerTemplate?.UID?.Split('_', 2)[0] is "WM060" or "BQ086")) return 24;
            }
            if (archetype == "red-monastery" && code == "XG036" && turn is 2 or 3)
                return price <= developed + 1 ? 25 : 5;
            if (archetype == "red-monastery" && code == "JC042" && turn <= 2) return 15;
            if (archetype == "shoggoth-locking" && code is "BQ058" or "BH029" && turn >= 3 &&
                !field.Any(row => row.PlayerTemplate?.UID?.StartsWith("BH027_", StringComparison.Ordinal) == true))
                return loyal && price <= developed + 1 ? 12 : 0;
            if (archetype == "purple-matriarch" && code == "JZ064" && loyal && price <= developed + 1 &&
                hand.Any(row =>
                    row.PlayerTemplate?.HasUnconditionalInherentKeyword("灵体") == true &&
                    CurrentPrice(game, seat, row) <= developed + 1 - price)) return 18;
            return 0;
        }

        private static double CriminalPayloadPriority(GameInitializer game, int seat, string code, List<CardInstance> field)
        {
            if (game.ZoneManager.GetGraveyardCards(seat).Any(row => row.PlayerTemplate?.UID?.StartsWith(
                code + "_", StringComparison.Ordinal) == true)) return -12;
            bool ready = field.Concat(game.ZoneManager.GetZoneCards(CardZone.Hand, seat)).Any(row =>
                row.PlayerTemplate is { } template && template.UID?.StartsWith("BQ082_", StringComparison.Ordinal) == true &&
                (row.CurrentZone == CardZone.AreaZone && row.IsExertingEffects ||
                 !template.CannotBePlayedNormally && game.TurnManager.CanPayNormalPlayLoyalty(seat, template) &&
                 CurrentPrice(game, seat, row) <= game.PlayerManager.GetAvailableMana(seat)));
            if (!ready) return 0;
            bool threat = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 3 - seat)
                .Any(row => !row.IsCovert && row.IsExertingEffects && row.CurrentPower >= 2);
            return code == "BQ086" ? threat ? 24 : 10 : threat ? 14 : 24;
        }

        private static int CurrentPrice(GameInitializer game, int seat, CardInstance card)
        {
            var template = card.PlayerTemplate;
            return Math.Max(0, template.Cost - game.EffectEngine.GetCostModification(seat, card,
                template.CardName, template.Organization));
        }

        private static double SilverFuelValue(GameInitializer game, int seat, CardInstance instance, BotLibraryRequest request,
            IEnumerable<CardInstance> hand, bool loyal)
        {
            var card = instance.PlayerTemplate;
            if (!loyal || card.CannotBePlayedNormally || card.ExtraCost != null || card.Cost < 0) return 0;
            if (game.EffectEngine.IsPlayerDrawBlocked(seat)) return 0;
            var turn = game.TurnManager;
            var ownAction = turn.FirstPlayerId == seat ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
            int available = game.PlayerManager.GetAvailableMana(seat);
            int cost = CurrentPrice(game, seat, instance);
            if (turn.CurrentPhase > ownAction || cost > available) return 2;
            int fuel = hand.Count(held => held.PlayerTemplate is { } next && next.Cost >= 0 &&
                !next.CannotBePlayedNormally && next.ExtraCost == null && next.SubCategories.Contains("法术") &&
                next.CategoryFlag.HasFlag(CardCategory.Sorcery) && game.PlayerManager.CanPayLoyalty(seat, next) &&
                CurrentPrice(game, seat, held) <= available - cost);
            return 7 + (fuel == 0 ? 9 : fuel == 1 ? 4 : 0) + (cost == 0 ? 4 : 0) -
                Math.Min(12, request.AdditionalCopies * Math.Max(1, cost * 3));
        }

        private static double MatchupAnswerValue(GameInitializer game, int seat, CardInstance instance, bool loyal,
            BotLibraryPurpose purpose)
        {
            var card = instance.PlayerTemplate;
            if (!loyal || card.Cost < 0 || card.CannotBePlayedNormally || card.ExtraCost != null ||
                !card.CanPlayAsResponse()) return 0;
            int ownMana = purpose == BotLibraryPurpose.Investigation
                ? game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat).Count
                : game.PlayerManager.GetAvailableMana(seat);
            if (CurrentPrice(game, seat, instance) > ownMana) return 0;
            var effect = BotTactics.CastEffect(card);
            if (effect?.Actions is not [ { Optional: false, ThenDependent: false } action ] ||
                !string.IsNullOrEmpty(action.RequirePredicate)) return 0;
            int enemy = 3 - seat;
            if (action.Verb is ActionVerb.TerminateStackPlay or ActionVerb.TerminateSelectedStackEntry)
            {
                int funds = purpose == BotLibraryPurpose.Investigation
                    ? game.ZoneManager.GetZoneCards(CardZone.AssetZone, enemy).Count
                    : game.PlayerManager.GetAvailableMana(enemy);
                int cards = game.ZoneManager.GetZoneCards(CardZone.Hand, enemy).Count;
                return funds >= 3 && cards >= 2 ? Math.Min(14, funds + cards * 2) : 0;
            }
            if (action.Verb is not (ActionVerb.Destroy or ActionVerb.Bounce)) return 0;
            double immediate = game.ZoneManager.GetZoneCards(CardZone.AreaZone, enemy)
                .Where(target => target != null && !target.IsCovert && !target.IsDying && !target.HasGuard &&
                    target.EffectiveControllerId == enemy && target.PlayerTemplate != null &&
                    game.CardManager.IsLegalPlayTarget(instance, target))
                .Select(target => Math.Min(12, target.CurrentPower * 2 + target.CurrentStrength +
                    (target.IsExertingEffects && target.PlayerTemplate.EffectDataList.Any(e => e?.Timing is
                        EffectTiming.CharacterActivated or EffectTiming.OnTurnStarted or EffectTiming.Continuous) ? 3 : 0)))
                .DefaultIfEmpty(0).Max();
            var rule = effect.Target;
            if (rule == null || rule.Kind != TargetKind.Character || rule.IsLocalZone ||
                rule.StructuredFilter || !string.IsNullOrEmpty(rule.Filter) || rule.SpecAlt != null ||
                rule.Restrictions.Any(condition => condition is not (TargetRestriction.None or TargetRestriction.Enemy)))
                return immediate;
            var cardsInDeck = game.ZoneManager.GetZoneCards(CardZone.Deck, enemy);
            var library = game.DeckManager.BotLibrary;
            int enemyFunds = purpose == BotLibraryPurpose.Investigation
                ? game.ZoneManager.GetZoneCards(CardZone.AssetZone, enemy).Count
                : game.PlayerManager.GetAvailableMana(enemy);
            bool window = game.TurnManager.CurrentPhase <= (game.TurnManager.FirstPlayerId == enemy
                ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
            if (!window && purpose != BotLibraryPurpose.Investigation) return immediate;
            double followup = cardsInDeck.Take(1).Concat(cardsInDeck.TakeLast(1)).Distinct()
                .Where(row => !library.CanReorder(enemy) || library.IsObserved(enemy, row))
                .Where(row => row.PlayerTemplate is { Cost: >= 0, ExtraCost: null,
                    CannotBePlayedNormally: false, PlayFromGraveyardOnly: false } body &&
                    body.CategoryFlag.HasFlag(CardCategory.Character) && !body.HasUnconditionalInherentKeyword("屏障") &&
                    game.TurnManager.CanPayNormalPlayLoyalty(enemy, body) && CurrentPrice(game, enemy, row) <= enemyFunds)
                .Select(row => Math.Min(6, row.PlayerTemplate.Power + row.PlayerTemplate.Strength * 0.5))
                .DefaultIfEmpty(0).Max();
            return immediate + followup;
        }

        // 取牌仍按本身的打法估值，缺资产时只给可消耗的材料额外加分。
        private static bool IsAssetMaterial(CardInstance card) =>
            EstablishAssetEligibility.IsEligible(card) && (card.IsPrintedEffectsSuppressed || card.TextBlanked ||
                !BotTactics.HasGraveDuelPayoff(card.PlayerTemplate));

        private static bool GraveLoyaltyReserve(GameInitializer game, int seat, CardInstance candidate)
        {
            if (!IsAssetMaterial(candidate)) return false;
            var hand = game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (hand.Count == 0) return false;
            var material = hand.Concat(game.ZoneManager.GetZoneCards(CardZone.Deck, seat))
                .Where(IsAssetMaterial).ToArray();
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

        private static double GraveBatchLoot(GameInitializer game, int seat, CardInstance candidate, BotLibraryRequest request,
            IEnumerable<CardInstance> field)
        {
            if (game.EffectEngine.IsPlayerDrawBlocked(seat)) return 0;
            int hand = game.ZoneManager.GetZoneCards(CardZone.Hand, seat).Count;
            var deck = game.ZoneManager.GetZoneCards(CardZone.Deck, seat);
            if (deck.Count <= request.Count + 2) return 0;
            var library = game.DeckManager.BotLibrary;
            if (library.IsObserved(seat, candidate)) return 0;
            var fixedCards = (request.FromBottom ? deck.TakeLast(request.Count) : deck.Take(request.Count))
                .Where(card => library.IsObserved(seat, card)).ToArray();
            double value = 0;
            foreach (var trigger in field.Concat(game.ZoneManager.GetZoneCards(CardZone.AttachedZone, seat))
                .Where(card => !card.IsCovert && card.IsExertingEffects)
                .SelectMany(card => card.PlayerTemplate?.EffectDataList?.Where(effect =>
                    effect?.Timing == EffectTiming.OnDeckCardsEnteredGraveyard &&
                    effect.EventCardRelation is "本方" or "" or null &&
                    effect.Condition?.Predicate is "Always" or "" or null &&
                    effect.OptionalPayCost <= 0 && !effect.HasModes &&
                    effect.Actions.Any(action => action?.Verb == ActionVerb.Draw) &&
                    (hand > 0 || !effect.Actions.Any(action => action?.Verb == ActionVerb.Discard))) ??
                    Enumerable.Empty<EffectData>()))
            {
                bool Matches(CardInstance card) => card.PlayerTemplate != null &&
                    (string.IsNullOrEmpty(trigger.EventCardFilter) || DeckSearchFilter.Matches(trigger.EventCardFilter, card));
                if (!Matches(candidate) || fixedCards.Any(Matches)) continue;
                var preferred = deck.Where(card => !library.IsObserved(seat, card) && Matches(card))
                    .OrderByDescending(card => card.PlayerTemplate.PlayableFromGraveyard ||
                        card.PlayerTemplate.HasUnconditionalInherentKeyword("传闻"))
                    .ThenBy(card => card.PlayerTemplate.Cost).ThenBy(card => card.UID, StringComparer.Ordinal).FirstOrDefault();
                if (candidate == preferred) value += hand < 4 ? 28 : 10;
            }
            return value;
        }
    }
}
