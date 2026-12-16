using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTurnPlanner
    {
        private Dictionary<(string Source, string Area), BotBrain.PlannedAction> _covertOffers;

        // Compare two already offered ways to place the same character in the same area.
        // The value of delaying information does not require an enemy to be there yet.
        private BotBrain.PlannedAction? SpendSurplus(BotBrain.PlannedAction? selected,
            Dictionary<string, BotBrain.PlanTrace> trace)
        {
            bool first = _snapshot.FirstPlayerId == _tactics.Seat;
            if ((!first && (_tactics.PlanOptions & BotPlanOptions.SecondSpare) == 0) ||
                _snapshot.CurrentPhase != (int)(first ? ActionFirst : ActionSecond) ||
                selected is not { Kind: PlayerIntent.Kind.PlayCard, Args.Length: 2,
                    SacrificeUids: null, CoreRenown: null } direct ||
                !_covertOffers.TryGetValue((Source(direct), direct.Args[1]), out var covert) ||
                !_hand.Any(c => c.Uid == Source(direct)) || Template(direct) is not { } body ||
                !body.CategoryFlag.HasFlag(CardCategory.Character) || body.ExtraCost != null ||
                body.Cost <= 0 || body.CannotBePlayedNormally || body.PlayFromGraveyardOnly ||
                !HasLoyalty(body, null) || Spend(direct) != body.Cost) return selected;

            var player = _snapshot.Players.Find(p => p.PlayerId == _tactics.Seat);
            string area = direct.Args[1];
            int fee = _snapshot.View.DeployCosts?.GetValueOrDefault(area, 1) ?? 1;
            // Unused temporary mana cannot fund a later combat window. _mana already
            // excludes earlier response commitments. Leave one ordinary mana for a tie.
            int tie = first && player.RemainingTieBreaks > 0 ? 1 : 0;
            int left = _mana - Math.Max(fee, player.TemporaryMana) - body.Cost - tie;
            if (fee < 0 || left < 0 || !_tactics.CanDelayBody(body, area)) return selected;

            int directLeft = _mana - body.Cost;
            var continuations = new List<(BotBrain.PlannedAction Move, int Cost)>();
            foreach (var row in _moves)
            {
                var next = row.Action;
                if (Source(next) == Source(direct) || next.Kind == PlayerIntent.Kind.EstablishAsset) continue;
                int cost = next.Kind switch
                {
                    PlayerIntent.Kind.DeployCovert => _snapshot.View.DeployCosts?.GetValueOrDefault(next.Args[1], 1) ?? 1,
                    PlayerIntent.Kind.ActivateAreaAbility => _tactics.AreaAbilityCost(next.Args[0], next.Args[1]),
                    _ => Spend(next)
                };
                if (cost <= 0 || cost > directLeft || !Independent(direct, next)) continue;
                if (cost > left || next.Kind == PlayerIntent.Kind.DeployCovert && player.DeployCovertCount == 1 &&
                    row.Score >= 35) return selected;
                if (continuations.Any(c => c.Cost + cost > left && c.Cost + cost <= directLeft &&
                    Independent(c.Move, next) && CountersRemain(direct, c.Move, next))) return selected;
                if (continuations.Count < 12) continuations.Add((next, cost));
            }

            covert.DelayedPlay = new BotBrain.SpareDeployment(_snapshot.TurnCount, Source(direct), area);
            if (trace != null)
                trace[covert.Key] = new BotBrain.PlanTrace(trace.GetValueOrDefault(direct.Key)?.PlanScore,
                    null, "conceal-with-surplus");
            return covert;
        }
    }

    internal sealed partial class BotTactics
    {
        // Area actions have no ManaPayment on AreaAbilitySnap. Resolve their public
        // effect exactly as the choice policy does, never from the authority engine.
        internal int AreaAbilityCost(string uid, string effectId)
        {
            if (Script.IO.CardTemplateLookup.ResolveByUid(Region(uid)?.TemplateUid) is not AreaCardData area)
                return int.MaxValue;
            AreaEffectFactory.EnsureEffects(area);
            return area.EffectDataList?.FirstOrDefault(e => e?.EffectId == effectId)?.Cost ?? int.MaxValue;
        }

        internal bool CanDelayBody(PlayerCardData body, string area)
        {
            if (AreaSlot(area) < 1 || _stack.Any(e => e.WonAreaUid == area)) return false;
            if (ClearsDistrict(body) && (HostileBodies(area) >= 2 || DistrictSweep(area) < 0)) return false;
            // Waiting would forfeit a main-phase sacrifice/removal sequence.
            return !_field[area].Any(c => c.ControllerId == _seat && Character(c)) ||
                !body.EffectDataList.Any(e => e?.Timing == EffectTiming.CharacterActivated && e.SacrificeCost != null);
        }

        private bool MatchesDeployment(BotBrain.SpareDeployment plan, ZoneCardRef card) =>
            plan.Turn == _snapshot.TurnCount && card is { IsHidden: false, IsCovert: true, Zone: CardZone.AreaZone }
            && card.Uid == plan.Uid && card.ZoneDetailId == plan.Area && card.ControllerId == _seat &&
            _snapshot.View?.PayableRevealUids?.Contains(card.Uid) == true &&
            _snapshot.View.PaidRevealBlockedUids?.Contains(card.Uid) != true &&
            _snapshot.View.BasicPaidRevealQuotes?.TryGetValue(plan.Uid, out int price) == true &&
            price >= 0 && price <= _player.AvailableMana;

        internal int DelayedReserve(BotBrain.SpareDeployment plan)
        {
            var card = Find(plan.Uid);
            if (_phase > CombatPower || !MatchesDeployment(plan, card) || HasPendingEnemyTarget(plan.Uid)) return 0;
            if (StagedReveal)
            {
                if (card.IsTapped || !RemainingContest(plan.Area)) return 0;
            }
            else if (!Pending(plan.Area, CombatManager.CombatType.Power)) return 0;
            int price = _snapshot.View.BasicPaidRevealQuotes[plan.Uid];
            int ordinary = _player.AvailableMana - _player.TemporaryMana;
            if (price > ordinary) return 0;
            bool tie = (!StagedReveal || _snapshot.FirstPlayerId == _seat) && _player.RemainingTieBreaks > 0;
            return Math.Min(ordinary, price + (tie ? 1 : 0));
        }

        internal double? DelayedTiming(BotBrain.SpareDeployment plan, ZoneCardRef card, PlayerCardData body)
        {
            if (!MatchesDeployment(plan, card) || HasPendingEnemyTarget(card.Uid)) return null;
            if (StagedReveal) return StagedTiming(plan, card, body);
            if (_phase > CombatPower) return null;
            int slot = AreaSlot(plan.Area);
            if (slot <= 0 || _phase >= CombatInvestigation && slot < _snapshot.CombatAreaNo) return null;
            if (ClearsDistrict(body) && DistrictSweep(plan.Area, card.Uid) < 0) return BotArchetypePolicy.Hold;
            // PreCombat is the last window before slot 1. Each following investigation
            // is preceded by the previous slot's post-power priority window.
            bool due = _phase == PreCombat && slot == 1 ||
                _phase == CombatPower && slot == _snapshot.CombatAreaNo + 1 ||
                _phase is CombatInvestigation or CombatStrength && slot == _snapshot.CombatAreaNo;
            return due && _stack.Length == 0 ? 120 : BotArchetypePolicy.Hold;
        }
    }
}
