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
        private int NextFirstSeat => _snapshot.FirstPlayerId is 1 or 2 ? 3 - _snapshot.FirstPlayerId : 0;
        private readonly Dictionary<string, bool> _nextSurvival = new();
        private readonly Dictionary<string, bool> _nextReady = new();
        private readonly Dictionary<int, int> _nextAssets = new();
        private WindowSpend[] _nextWindowOptions;

        private bool RemainsForNextAction(ZoneCardRef card)
        {
            if (card.Uid == null) return false;
            if (_nextSurvival.TryGetValue(card.Uid, out bool survives)) return survives;
            return _nextSurvival[card.Uid] = CalculateNextSurvival(card);
        }

        private bool CalculateNextSurvival(ZoneCardRef card)
        {
            if (card.Uid == null || ProjectedStack.Cards.GetValueOrDefault(card.Uid)?.Departure != null ||
                (card.ZoneDetailId != null && ProjectedClaimant(card.ZoneDetailId) != 0)) return false;
            // Only rule out a role that is certain to die. The winner may divide ordinary battle damage.
            if (!Character(card) || HasBattleImmunity(card) || !Pending(card.ZoneDetailId, CombatType.Strength)) return true;
            var state = ProjectedStack.Cards.GetValueOrDefault(card.Uid);
            if (state == null || ProjectedDamageProtection(state, ProjectedStack) ||
                ProjectedBattleLoss(card, ProjectedStack) < state.Health) return true;
            return _field[card.ZoneDetailId].Count(other => other.ControllerId == card.ControllerId && Character(other) &&
                ProjectedStack.Cards.GetValueOrDefault(other.Uid)?.Departure == null) > 1 || card.ControllerId != _seat;
        }

        private int NextRoundMana(int seat)
        {
            if (_nextAssets.TryGetValue(seat, out int count)) return count;
            return _nextAssets[seat] = _cards.Count(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == seat &&
                c.Uid != null && ProjectedStack.Cards.GetValueOrDefault(c.Uid)?.Departure == null);
        }

        private bool ReadyNextAction(ZoneCardRef card)
        {
            if (!RemainsForNextAction(card)) return false;
            if (_nextReady.TryGetValue(card.Uid, out bool ready)) return ready;
            return _nextReady[card.Uid] = CanResetNextAction(card);
        }

        private bool CanResetNextAction(ZoneCardRef card)
        {
            if (!(ProjectedStack.Cards.GetValueOrDefault(card.Uid)?.Tapped ?? card.IsTapped) || card.Zone == CardZone.AssetZone)
                return true;
            bool sealedCard = _cards.Any(c => c.Zone == CardZone.SealedZone && c.SealedByUid == card.Uid);
            bool blocked = _cards.Any(source => ActiveFieldCard(source) && RemainsForNextAction(source) &&
                Template(source)?.EffectDataList?.Any(effect => effect != null &&
                    (effect.SkipAttachedAreaReset && source.Zone == CardZone.AttachedZone && source.AttachedToUid == null &&
                        source.ZoneDetailId == card.ZoneDetailId ||
                     source.ControllerId != card.ControllerId && (effect.EnemyCharacterResetTax > 0 ||
                        sealedCard && effect.StaticEffects?.Any(rule => rule?.Kind == StaticKind.NoUntapWithSealedCards) == true))) == true);
            return !blocked;
        }

        private int NextActionPower(ZoneCardRef card)
        {
            return ReadyNextAction(card) ? PowerWithInitiative(card, NextFirstSeat) : 0;
        }

        private int PowerWithInitiative(ZoneCardRef card, int firstSeat)
        {
            // 换先手不等于现身。背面沿用规则势力，不读取印刷或授予的白星。
            if (card.IsCovert) return Stat(card, CombatType.Power);
            var template = Template(card);
            int first = card.FinalIconCounts?.GetValueOrDefault("先手势力")
                ?? (card.IconLossAttrs?.Contains("先手势力") == true ? 0 :
                    (card.PrintedEffectsSuppressed ? 0 : template?.FirstStrikePower ?? 0) +
                    (card.GrantedAttributes?.GetValueOrDefault("先手势力") ?? 0));
            return card.CurrentPower + (card.ControllerId == firstSeat ? first : 0);
        }

        private double RawNextWindowReactionValue(ZoneCardRef card, PlayerCardData template = null)
        {
            if (_phase < ActionSecond || card?.Zone != CardZone.Hand || card.ZoneOwnerId != _seat ||
                NextFirstSeat == 0 || (template ??= Template(card)) == null || template.ExtraCost != null ||
                !template.CanPlayAsResponse() || template.LimitToActionPhaseOnly || !MeetsLoyalty(template) ||
                template.Cost < 0 || template.Cost > NextRoundMana(_seat)) return 0;
            int enemy = 3 - _seat;
            bool counter = IsCounter(template);
            bool boardAnswer = CastEffect(template)?.Actions?.Any(a => a?.Verb is ActionVerb.Destroy or ActionVerb.Bounce or
                ActionVerb.DealDamage or ActionVerb.Tap) == true;
            if (!counter && !boardAnswer) return 0;
            bool threatened = _opponent?.Hand.Any(held => held.Card != null && held.Card.Cost >= 0 &&
                held.Card.Cost <= NextRoundMana(enemy) && !held.BlockedByLoyalty && !held.Card.CannotBePlayedNormally &&
                !held.Card.PlayFromGraveyardOnly && (held.Card.Cost >= 3 ||
                    held.Card.EffectDataList?.Any(e => e?.Timing == EffectTiming.EnterTrigger) == true)) == true;
            bool targetOnBoard = boardAnswer && _field.Any(group => group.Any(role => role.ControllerId == enemy &&
                Character(role) && !role.HasGuard && !HasBattleImmunity(role) && RemainsForNextAction(role)));
            return threatened ? (NextFirstSeat == enemy ? 9 : 6) : targetOnBoard ? 5 :
                counter && _opponent == null && NextFirstSeat == enemy && EnemyHand >= 2 ? 3 : 0;
        }

        internal double NextWindowReactionValue(ZoneCardRef card, PlayerCardData template = null)
        {
            double value = RawNextWindowReactionValue(card, template);
            if (value <= 0) return 0;
            var options = NextWindowOptions();
            var alternative = options.Where(option => option.Source != card.Uid).ToArray();
            int mana = NextRoundMana(_seat);
            int cost = (template ?? Template(card)).Cost;
            double opportunity = PlanWindowBudget(alternative, mana).Value - PlanWindowBudget(alternative.Where(option =>
                option.Window != "next:response"), mana - cost).Value;
            return Math.Max(0, value - opportunity);
        }

        private int NextWindowReplayPrice(PlayerCardData card, int seat)
        {
            if (card == null || card.Cost < 0 || card.CannotBePlayedNormally || card.PlayFromGraveyardOnly ||
                card.ExtraCost != null || !MeetsLoyalty(card, seat)) return int.MaxValue;
            return card.Cost;
        }

        internal double NextWindowReattachValue(ZoneCardRef host)
        {
            if (_phase < CombatInvestigation || host?.ZoneDetailId == null || !RemainsForNextAction(host)) return 0;
            int budget = NextRoundMana(_seat);
            var options = NextWindowOptions();
            double without = PlanWindowBudget(options.Where(option => option.Window != "next:attach"), budget).Value;
            double with = PlanWindowBudget(options, budget).Value;
            double value = Math.Max(0, with - without);
            return ReadyNextAction(host) ? value : value * 0.4;
        }

        private WindowSpend[] NextWindowOptions()
        {
            if (_nextWindowOptions != null) return _nextWindowOptions;
            var options = new List<WindowSpend>();
            int mana = NextRoundMana(_seat);
            var grave = _snapshot.GraveyardLocked ? Array.Empty<ZoneCardRef>() : Grave(_seat);
            foreach (var card in _cards)
            {
                if (card.ZoneOwnerId != _seat || card.Uid == null || Template(card) is not { } template) continue;
                if (card.Zone == CardZone.Hand)
                {
                    double reaction = RawNextWindowReactionValue(card, template);
                    if (reaction > 0) options.Add(new WindowSpend(card.Uid, "next:response", template.Cost, reaction));
                    int price = NextWindowReplayPrice(template, _seat);
                    if (price <= mana && template.CategoryFlag.HasFlag(CardCategory.Attachment) &&
                        template.TargetRules?.Any(rule => rule?.Kind == TargetKind.Character &&
                            rule.Restrictions?.Any(restriction => restriction != TargetRestriction.Friendly) != true) == true)
                        options.Add(new WindowSpend(card.Uid, "next:attach", price,
                            Math.Min(5, Math.Max(0, template.Strength + template.Power * 2) + 1)));
                    if (price <= mana && CastEffect(template) is { HasModes: false } effect &&
                        effect.Condition?.Predicate is null or "" or "Always")
                    {
                        foreach (var route in GraveRoutes(effect, price, payer: _seat).Where(route => !route.NeedsDuelWin))
                            foreach (var payload in grave)
                            {
                                var body = Template(payload);
                                if (body == null || route.Limit is int cap && body.Cost > cap ||
                                    !DeckSearchFilter.Matches(route.Filter, new CardInstance(body, payload.Uid)
                                        { OwnerId = _seat, CurrentZone = CardZone.Graveyard }, frozenSubCategories: payload.SubCategories)) continue;
                                bool attach = body.CategoryFlag.HasFlag(CardCategory.Attachment) && body.TargetRules?.Any(rule =>
                                    rule?.Kind == TargetKind.Character && rule.Restrictions?.Any(r => r != TargetRestriction.Friendly) != true) == true;
                                if (!body.CategoryFlag.HasFlag(CardCategory.Character) && !attach || route.Direct && attach) continue;
                                int replay = route.Direct ? 0 : NextWindowReplayPrice(body, _seat);
                                if (replay > mana - price) continue;
                                double value = Math.Clamp(body.Strength + body.Power * 2 + 1, 1, 8) * (route.EntersTapped ? 0.6 : 1);
                                options.Add(new WindowSpend(card.Uid, attach ? "next:attach" : "next:recovery",
                                    price + replay, value, Payload: payload.Uid));
                            }
                    }
                }
                else if (card.Zone == CardZone.Graveyard && _snapshot.GraveyardLocked == false &&
                    template.PlayableFromGraveyard && !template.CannotBePlayedNormally && template.ExtraCost == null &&
                    template.CategoryFlag.HasFlag(CardCategory.Character) && template.Cost is >= 0 &&
                    template.Cost <= mana && MeetsLoyalty(template))
                {
                    double value = Math.Clamp(template.Strength + template.Power * 2 + 1, 1, 8);
                    options.Add(new WindowSpend(card.Uid, "next:recovery", template.Cost, value));
                }
            }
            return _nextWindowOptions = options.ToArray();
        }

        internal double PreserveForNextContest(string area, PlayerCardData response)
        {
            if (_phase < PreCombat || _phase > CombatPower || response == null ||
                ProjectedClaimant(area) is 1 or 2) return 0;
            int sameArea = NextRoundClaimMargin(area);
            if (sameArea >= -1 || !(_snapshot.AreaCards?.Any(region => region?.Uid != null && region.Uid != area &&
                NextRoundClaimMargin(region.Uid) is >= -2 and <= 1) ?? false)) return 0;
            var held = _cards.FirstOrDefault(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.TemplateUid == response.UID);
            return Math.Min(9, NextWindowReactionValue(held, response));
        }
    }
}
