using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private const string AllyRemoval = "JC094_1_SacrificeAllyDestroyTarget";
        private const string AllyDraw = "JC096_1_SacrificeThenDraw";
        private const string TimeCurb = "JC044_B_RemoveTimeMarkerToCurb";
        private const string SkullTime = "JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea";
        private const double DeclinePaidAction = -10000;

        private bool ReusableAlly(ZoneCardRef card) => !_snapshot.GraveyardLocked &&
            card is { IsHidden: false } && IsCard(card, "JC085") && card.OwnerId == _seat &&
            Template(card) is { } template && MeetsLoyalty(template);

        // Losing a ready character can concede a district even when its printed cost is low.
        private double LostClaim(ZoneCardRef card)
        {
            string area = card.ZoneDetailId;
            if (card.IsTapped || string.IsNullOrEmpty(area) || !Pending(area, CombatType.Power)) return 0;
            int gap = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            int delta = Stat(card, CombatType.Power) * (card.ControllerId == _seat ? -1 : 1);
            return ClaimSwing(area, gap, gap + delta);
        }

        // Forecast only the next contest. A choice of damage recipients is not a forced loss.
        internal bool LastUse(ZoneCardRef card)
        {
            if (card == null || card.ControllerId != _seat || !Character(card)) return false;
            if (!string.IsNullOrEmpty(card.ZoneDetailId) && _stack.Any(e => e.WonAreaUid == card.ZoneDetailId))
                return ReturnsToLibrary(card);
            if (_stack.Length != 0)
                return _stack.Length == 1 && IsEnemy(_stack[0]) && !_stack[0].FaceDown &&
                    !_stack[0].BoardForecastOpaque && AimsAt(_stack[0], card.Uid) &&
                    ProjectedStack.Cards.GetValueOrDefault(card.Uid)?.Departure == ActionVerb.Destroy;
            string area = card.ZoneDetailId;
            if (_phase != TurnManager.TurnPhase.CombatInvestigation || _snapshot.CombatAreaNo <= 0 ||
                AreaSlot(area) != _snapshot.CombatAreaNo || RemainingDefense(card) <= 0 ||
                BattleLoss(card) < RemainingDefense(card) || PreventsDamage(card) || HasBattleImmunity(card)) return false;
            return !_field[area].Any(other => other.Uid != card.Uid && other.ControllerId == _seat &&
                !other.IsCovert && other.CurrentDefense > 0);
        }

        internal bool CanCashIn => (PlanOptions & BotPlanOptions.Recycle) != 0 &&
            (_stack.Length != 0 || _phase == TurnManager.TurnPhase.CombatInvestigation) && _cards.Any(LastUse);

        // After the final influence contest even a small, non-renewable body can fund a short hand.
        internal bool SpentBody(ZoneCardRef card)
        {
            if (_stack.Length != 0 || card?.ControllerId != _seat || !Character(card) ||
                _phase is not (TurnManager.TurnPhase.CombatPower or TurnManager.TurnPhase.EndCleanup) ||
                _cards.Count(c => c.ZoneOwnerId == _seat && c.Zone == CardZone.Hand) > 2 ||
                FollowingAttachments(new[] { card.Uid }).Any() || !ReturnsToLibrary(card)) return false;
            if (_phase == TurnManager.TurnPhase.CombatPower && (_snapshot.CombatAreaNo <= 0 ||
                _snapshot.AreaCards.Any(a => AreaSlot(a.Uid) > _snapshot.CombatAreaNo))) return false;
            return ReusableAlly(card) || Template(card) is { Cost: >= 0 and <= 2, Investigation: 0,
                FirstStrikeInvestigation: 0 } && card.CurrentInvestigation == 0 && card.CurrentPower == 0 &&
                card.CurrentStrength <= 1;
        }

        // A short hand alone does not justify spending an investigation character.
        // Check again against the server's actual payment list after the spell is submitted.
        internal string WhisperSpare(IReadOnlyCollection<string> legal = null) =>
            _cards.Where(c => c.ControllerId == _seat && Character(c) && (legal == null || legal.Contains(c.Uid)) &&
                (c.CategoryFlagOverride == 0 || ((CardCategory)c.CategoryFlagOverride & CardCategory.Character) != 0) &&
                !FollowingAttachments(new[] { c.Uid }).Any() &&
                (ReusableAlly(c) || Template(c) is { Cost: >= 0 and <= 2, Investigation: 0, FirstStrikeInvestigation: 0 }
                    && c.CurrentInvestigation == 0 && c.CurrentFirstStrikeInvestigation == 0 && c.CurrentPower == 0 &&
                    c.CurrentStrength <= 1))
                .OrderByDescending(ReusableAlly).ThenBy(AllyPrice).FirstOrDefault()?.Uid;

        internal string RefillVictim(IEnumerable<string> options, bool patient) =>
            options?.Select(Find).Where(c => LastUse(c) || patient && SpentBody(c))
                .OrderByDescending(ReusableAlly).ThenBy(c => Template(c)?.Cost).FirstOrDefault()?.Uid;

        internal bool DeferredRefill(int price)
        {
            var payment = _cards.FirstOrDefault(LastUse);
            if (payment == null && (PlanOptions & BotPlanOptions.Patient) != 0)
                payment = _cards.FirstOrDefault(SpentBody);
            if (payment == null) return false;
            return _snapshot.FirstPlayerId != _seat || _player.RemainingTieBreaks <= 0 ||
                _player.AvailableMana > price || !PrivilegeOpportunities(_seat, replaced: payment).Any(value => value > 0);
        }

        private double AllyPrice(ZoneCardRef card)
        {
            if (KeeperCash(card)) return -65;
            if (Modern && IsCard(card,"JC119") && NaturalDeath(card)) return 100;
            if ((PlanOptions & BotPlanOptions.Recycle) != 0 && LastUse(card)) return 0;
            if ((PlanOptions & BotPlanOptions.Recycle) == 0 && _stack.Any(entry => IsEnemy(entry) && AimsAt(entry, card.Uid) &&
                (entry.Impact.HasFlag(StackImpact.Removal) || entry.FixedTargetDamage is int damage &&
                    !PreventsDamage(card) && damage >= RemainingDefense(card)))) return 0;
            double value = ReusableAlly(card) ? 3 : TraumaBoardValue(card) +
                4 * RefillStrength(Template(card), DrawBlocked(_seat));
            return Math.Max(0, value - LostClaim(card) - (card.IsTapped ? 2 : 0) -
                FollowingAttachments(new[] { card.Uid }).Sum(c => AttachmentDepartureValue(c, throughHost: true)));
        }

        // Use the same material for ranking and for the eventual server choice request.
        private ActivationPaymentSnap PaidMaterial(string uid, string effectId, string target)
        {
            if (effectId is not (AllyRemoval or AllyDraw or TimeCurb)) return null;
            var quote = _snapshot.View?.ActivationAbilities?.Find(a => a.SourceUid == uid &&
                a.EffectId == effectId && a.Activatable);
            if (quote == null) return null;
            var slot = effectId == TimeCurb ? ActivationCostSlot.Markers : ActivationCostSlot.Sacrifice;
            var options = quote.PaymentOptions?.Find(o => o.Slot == slot && o.Amount == 1);
            IEnumerable<ActivationPaymentSnap> candidates = quote.FixedPayment ?? options?.Candidates;
            if (effectId == TimeCurb)
            {
                // The two equivalent time-marker names prevent the single-name payment projection.
                // The client rechecks this preference against the server's actual option UIDs.
                candidates ??= _cards.Where(c => !c.IsHidden && c.ControllerId == _seat &&
                        c.Zone is CardZone.AreaZone or CardZone.AttachedZone or CardZone.CouncilZone &&
                        (c.Counters?.GetValueOrDefault(GameMarkers.Time) > 0 ||
                         c.Counters?.GetValueOrDefault("时间标记") > 0))
                    .Select(c => new ActivationPaymentSnap(c.Uid, ActionVerb.RemoveCounter, GameMarkers.Time, 1));
                return candidates.Where(p => p.Verb == ActionVerb.RemoveCounter && Find(p.Uid) is { IsHidden: false })
                    .OrderByDescending(p => TimePaymentValue(p.Uid)).FirstOrDefault();
            }
            var source = Find(uid);
            return candidates?.Where(p => p.Verb == ActionVerb.Sacrifice && p.Uid != target &&
                    Find(p.Uid) is { IsHidden: false, IsCovert: false } ally && ally.ControllerId == _seat &&
                    (effectId != AllyRemoval || p.Uid != uid && ally.ZoneDetailId == source?.ZoneDetailId))
                .OrderBy(p => AllyPrice(Find(p.Uid))).FirstOrDefault();
        }

        internal Dictionary<ActivationCostSlot, ActivationPaymentSnap[]> PaidActionMaterials(
            string uid, string effectId, string target)
        {
            var payment = PaidMaterial(uid, effectId, target);
            if (payment == null) return null;
            var slot = effectId == TimeCurb ? ActivationCostSlot.Markers : ActivationCostSlot.Sacrifice;
            return new() { [slot] = new[] { payment } };
        }

        internal double? PaidActionBonus(string uid, string effectId, string target, int mana)
        {
            if (effectId is not (AllyRemoval or AllyDraw or TimeCurb or SkullTime)) return null;
            var source = Find(uid);
            if (source == null || source.IsHidden || source.ControllerId != _seat) return DeclinePaidAction;
            if (effectId == SkullTime) return SkullBenefit(source, Find(target));
            var material = Find(PaidMaterial(uid, effectId, target)?.Uid);
            if (material == null) return DeclinePaidAction;
            if (effectId == TimeCurb)
            {
                double gain = _snapshot.AreaMarks.Where(m => m != null && (_seat == 1 ? m.P2 : m.P1) > 0)
                    .Select(m => CurbLoss(m.AreaUid, 1, 3 - _seat)).DefaultIfEmpty(0).Min();
                double payment = TimePaymentValue(material.Uid);
                gain += PreserveDraw && (IsCard(material, "JC045") || IsCard(material, "TK009"))
                    ? payment : Math.Min(0, payment);
                return gain > 0 ? 35 + gain : DeclinePaidAction;
            }
            double price = AllyPrice(material);
            if (effectId == AllyDraw)
            {
                if (mana < 1 || DrawBlocked(_seat) || LibraryBudget() <= 0) return DeclinePaidAction;
                bool last = (PlanOptions & BotPlanOptions.Recycle) != 0 && LastUse(material);
                if (_phase == TurnManager.TurnPhase.CombatInvestigation && _stack.Length == 0 && !last && !KeeperCash(material))
                    return DeclinePaidAction;
                double draw = last && source == material ? 9 :
                    9 - price - ProgressTapLoss(uid) + Math.Min(0, LostClaim(source));
                return draw > 0 ? 35 + draw : DeclinePaidAction;
            }
            var victim = Find(target);
            if (victim == null || victim.ControllerId != 3 - _seat || victim.HasGuard ||
                victim.IsHidden && !victim.IsCovert || HasBattleImmunity(victim)) return DeclinePaidAction;
            // A covert is worth its public board presence only. The target need not share the ally's area.
            double value = victim.IsCovert ? 6 : TraumaBoardValue(victim);
            double net = value + LostClaim(victim) - price;
            if (ReusableAlly(material) && mana >= 2) net += 3;
            return net > 0 ? 35 + net : DeclinePaidAction;
        }

        private double SkullBenefit(ZoneCardRef skull, ZoneCardRef recipient)
        {
            if (recipient == null || recipient.IsHidden || recipient.Uid == skull.Uid ||
                string.IsNullOrEmpty(recipient.ZoneDetailId)) return DeclinePaidAction;
            string area = recipient.ZoneDetailId;
            int marks = (Region(area)?.Counters?.GetValueOrDefault(GameMarkers.Time) ?? 0) +
                _cards.Where(c => !c.IsHidden && c.ZoneDetailId == area && c.Uid != skull.Uid && c.Uid != area)
                    .Sum(c => c.Counters?.GetValueOrDefault(GameMarkers.Time) ?? 0);
            double ruin = marks >= 3 && DestructionMarks(area) == 0 ? RuinPlacement(area) : 0;
            bool priest = IsCard(recipient, "JC045") || IsCard(recipient, "TK009");
            if (priest && recipient.ControllerId != _seat) return DeclinePaidAction;
            double gain = ruin + LostClaim(skull) - ProgressTapLoss(skull.Uid) - 8;
            if (priest && !recipient.IsTapped && !recipient.PrintedEffectsSuppressed && Pending(area, CombatType.Power))
            {
                int gap = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
                if (skull.ZoneDetailId == area && !skull.IsTapped) gap -= Stat(skull, CombatType.Power);
                gain += ClaimSwing(area, gap, gap + 1);
            }
            return gain > 5 ? 35 + gain : DeclinePaidAction;
        }

        internal double PlacementImpact(ZoneCardRef card, string area, int mana)
        {
            if (card == null || card.IsHidden || string.IsNullOrEmpty(area)) return 0;
            // EntryTactics already rewards positive sweeps. Penalize only the missing downside.
            if (IsCard(card, "JC052")) return Math.Min(0, DistrictSweep(area)) * 2;
            if (!IsCard(card, "JC085") && !IsCard(card, "JC094")) return 0;
            bool ally = IsCard(card, "JC085");
            double replay = ally && card.Zone == CardZone.Graveyard && mana >= 2 ? 8 : 0;
            if (!_field[area].Any(c => !c.IsHidden && !c.IsCovert && c.ControllerId == _seat &&
                (ally ? IsCard(c, "JC094") && !c.PrintedEffectsSuppressed : ReusableAlly(c)))) return replay;
            double best = _cards.Where(c => c.ControllerId == 3 - _seat && c.Zone == CardZone.AreaZone &&
                    (c.IsCovert || Character(c)) && !c.HasGuard && !HasBattleImmunity(c))
                .Select(c => c.IsCovert ? 6 : TraumaBoardValue(c)).DefaultIfEmpty(0).Max();
            return replay + (best > 0 ? 14 + Math.Min(24, best) : 0);
        }
    }
}
